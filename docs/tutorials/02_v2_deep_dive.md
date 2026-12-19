# Tutorial: Glacier.Mobile v2.0.0 Deep Dive

`Glacier.Mobile` (`v2.0.1`) ships a retained-mode UI tree, touch disambiguation, Skia/Vulkan/Metal swapchain HAL, and `Glacier.Onnx` inference host on `.NET 10`. This tutorial walks through the v2.0.0 subsystems, their actual trade-offs, and the places where the runtime refuses to lie to you.

---

## 1. Frame Loop, Dirty Tracking, and `DisplayMetrics`

Idle mobile screens should not burn battery repainting identical pixels at 120 Hz. `MobileApplication.Step(float dt)` drains `TouchRingBuffer`, advances animations via `RootView?.Update(dt)`, and skips `RenderFrame()` when `SkipIdleFrames` is `true` and nothing is dirty or animating.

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
    Tick["MobileApplication.Step(dt)"] --> Drain["Drain TouchRingBuffer (stackalloc 64)"]
    Drain --> Update["RootView.Update(dt)"]
    Update --> Check{"Dirty or HasActiveAnimations?"}
    Check -->|No| Skip["SkippedIdleFrameCount++"]
    Check -->|Yes| Render["Compositor.BeginFrame / RenderTree / EndFrame"]
    Render --> A11y["SemanticsBridge?.PublishTree(...)"]

    style Tick fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style Check fill:#131419,stroke:#f59e0b,color:#e5e7eb
    style Render fill:#181a20,stroke:#06b6d4,color:#e5e7eb
```

When rotation or a software keyboard changes the usable viewport, call `UpdateDisplayMetrics(DisplayMetrics)` instead of rebuilding the view tree by hand. That resizes the backing swapchain, flags `RootView` for re-measure, and forces a fresh frame.

`SafeAreaView` reads `DisplayMetrics.EffectiveContentInsets`, which takes the element-wise maximum of `SafeAreaInsets` and `ImeInsets`. Your content stays clear of notches on top and keyboards on the bottom without manual arithmetic.

```csharp
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;

var safe = new SafeAreaView
{
    BackgroundColor = Color4.DarkBackground,
    Content = new Label("Clear of notch and keyboard")
};

var withKeyboard = DisplayMetrics.DefaultPhoneSafeArea with
{
    ImeInsets = new Thickness(0f, 0f, 0f, 280f),
    Orientation = DisplayOrientation.Portrait
};

safe.ApplyDisplayMetrics(withKeyboard);
```

Set `RespectTop`, `RespectBottom`, or `IncludeImeInsets` to `false` when a map or camera preview intentionally bleeds under system bars.

---

## 2. Swapchain HAL and Honest Hardware Gating

Many cross-platform frameworks silently fall back to software rasterization and still report GPU acceleration, which makes CI benchmarks look miraculous right up until a phone gets warm. `Glacier.Mobile` refuses to play along.

| Type | Target | Headless Fallback Behavior | Failure When `AllowHeadlessFallback = false` |
| :--- | :--- | :--- | :--- |
| `HeadlessSwapchain` | CI / CPU tests | Double-buffered `SKBitmap` (`Rgba8888`) | Never fails for valid `bufferCount > 0` |
| `VulkanMobileSwapchain` | Win32 / Android / Linux | Falls back only when no surface/GPU is requested and `AllowHeadlessFallback = true` | Throws `InvalidOperationException` or `PlatformNotSupportedException` |
| `MetalMobileSwapchain` | iOS / Mac Catalyst / macOS | Falls back only on non-Apple hosts with zero handles and `AllowHeadlessFallback = true` | Throws `PlatformNotSupportedException` on Windows/Linux |

Check `VulkanMobileSwapchain.IsVulkanLoaderAvailable` before requesting an offscreen GPU context in portable tests:

```csharp
using Glacier.Mobile.Rendering;

if (VulkanMobileSwapchain.IsVulkanLoaderAvailable)
{
    using var gpuSwapchain = VulkanMobileSwapchain.CreateOffscreenGpu(393, 852);
    using var compositor = new SkiaCompositor(gpuSwapchain);
    // Present real GPU-backed frames via GRContext.CreateVulkan.
}
```

Headless cloud runners often ship `vulkan-1.dll` or `libvulkan.so.1` with zero physical ICD drivers, returning `VkResult -9`. Catch `InvalidOperationException` when probing offscreen Vulkan on headless CI, or mark GPU-requiring tests with `[Trait("Hardware", "Gpu")]`.

---

## 3. Touch Dispatch, `GestureArena`, and Spring Physics

A button inside a `ScrollView` creates a classic mobile ambiguity: did the user mean to press the button or scroll past it? `GestureArena` settles that dispute per pointer without firing both callbacks.

1. On `TouchPhase.Began`, `MobileApplication.DispatchTouch` hit-tests `RootView`, records the target in `PointerCaptureTable`, and walks up the parent chain via `ProcessTouchWithArena`.
2. Every recognizer along that path registers with `GestureArena.AddCompetitor(pointerId, recognizer)`.
3. `TapGestureRecognizer` waits in `GestureState.Possible` while `PanGestureRecognizer` tracks distance from the initial `TouchSnapshot` against `TouchSlop` (`8.0f` dp by default).
4. If the finger lifts within `10dp` squared (`MaxTapMovementSq = 100f`) and under `0.5s`, `TapGestureRecognizer` fires `Tapped`.
5. If movement reaches `8.0f` dp first, `PanGestureRecognizer` enters `GestureState.Began` and calls `GestureArena.TryClaim(pointerId, recognizer)`, which resets every competing recognizer on that pointer.

```csharp
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Animation;

var spring = new SpringAnimation(0f)
{
    Stiffness = 320f,
    DampingRatio = 0.85f
};

// Redirecting mid-flight preserves current velocity instead of snapping.
spring.AnimateTo(240f);
spring.Step(1f / 120f);
spring.AnimateTo(120f);
```

`SpringAnimation.Step` delegates to `GestureKernels.StepSpringBatch`, which runs the same closed-form damped harmonic solver used for rubber-band scroll bounce.

---

## 4. `VirtualList` Recycling, `FlexLayout`, and `GridLayout`

`FlexLayout` handles one-dimensional rows and columns with `FlexGrow`, `FlexShrink`, `FlexJustify`, `FlexAlign`, and `Wrap`. `GridLayout` handles two-dimensional tracks with `GridLength.Pixels`, `GridLength.Star`, `GridLength.Auto`, and row/column spans. Neither container virtualizes off-screen children.

Use `VirtualList` whenever item count outgrows a screen or two. `VirtualList` keeps prefix sums in 64-item blocks (`GetItemTop`, `FindIndexAtOffset`) and recycles off-screen views through per-`viewType` stacks capped at 32 entries.

```csharp
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;

var rows = new string[100_000];
for (int i = 0; i < rows.Length; i++) rows[i] = $"Sensor #{i}";

var list = new VirtualList
{
    Width = 393f,
    Height = 440f,
    OverscanItems = 2,
    Adapter = new DelegateVirtualListAdapter<string>(
        rows,
        createView: _ => new Label { FontSize = 14f, Height = 44f },
        bindView: (view, text, _) => ((Label)view).Text = text,
        fixedItemHeight: 44f)
};
```

Two operational constraints matter here:
- Pre-allocate string labels (or format into reused buffers) if you want `0 B/frame` during steady-state scrolling. `PolarisTableVirtualAdapter` reads `Float32Series.AsFloatMemory()` zero-copy, though formatting brand-new label strings on first visit still warms `TextShaper`.
- `EstimateItemHeight` drives scroll offsets and thumb ratios. Variable heights work when `EstimateItemHeight` matches what `BindView` measures; wild mismatches make the scrollbar thumb jump.

---

## 5. HarfBuzz Shaping, IME Composition, and `SemanticsTree`

`Label` and `TextInput` route text through `TextShaper.ShapeSingleLine`, which caches `HarfBuzzSharp.Font` handles per `SKTypeface` and stores up to 512 shaped `SKTextBlob` entries in an LRU cache. Each `ShapedLine` retains `CaretOffsets` so `TextInput` maps a tap X coordinate directly to a character cluster via `HitTestCluster`.

`TextInput` decouples platform keyboards behind `ITextInputBridge` (`AndroidImeBridge`, `IosTextInputBridge`, and `HeadlessTextInputBridge` for CI):

```csharp
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Controls;

using var ime = new HeadlessTextInputBridge();
var field = new TextInput(hintText: "Access Token")
{
    Width = 260f,
    IsPassword = true,
    ImeBridge = ime
};

field.FocusAndShowIme();
ime.SimulateComposing("tok");
ime.SimulateCommit("token_v2");
ime.SimulateBackspace(); // "token_v"
field.Undo();           // restores "token_v2" (32-entry undo cap)
```

During `RenderFrame()`, `MobileApplication` walks `RootView.CollectSemantics` and publishes a flat `SemanticsTree` snapshot to `ISemanticsBridge` (`AndroidAccessibilityBridge` for TalkBack, `IosAccessibilityBridge` for VoiceOver, `HeadlessSemanticsBridge` for tests). Invisible views (`IsVisible = false`) drop out of the tree, `Switch` and `CheckBox` emit `SemanticsFlags.Checked`, `TabBar` marks the active tab with `SemanticsFlags.Selected`, and password `TextInput` nodes set `SemanticsFlags.Password` while redacting `Value` to `string.Empty`. Screen readers do not need to read your API key out loud on a crowded train.

---

## 6. On-Device Edge Inference (`GlacierOnnxEdgeRunner`)

`EdgeInferenceHost` pairs capability probing (`EdgeDeviceProfile.DetectCurrent()`) with a `Glacier.Onnx` execution bridge (`GlacierOnnxEdgeRunner`). `DetectCurrent()` inspects CPU SIMD instructions (`AVX-512+VNNI`, `AVX2+VNNI`, `ARM64 NEON+DotProd`) and Vulkan loader presence, and reports `EdgeAcceleratorKind.CpuSimd` honestly until an accelerator delegate actually runs.

```csharp
using Glacier.Mobile.Edge;
using Glacier.Onnx.Ir;

using var graph = new GlacierGraph { Name = "mlp" };
graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Float32, Shape = [1, 4] });
graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float32, Shape = [1, 2] });
graph.Initializers["w"] = GlacierTensor.FromFloats("w", [1f, 0f, 0f, 1f, 0.5f, -0.5f, 0.5f, -0.5f], [4, 2]);
graph.Nodes.Add(new GlacierNode { Name = "mm", OpType = GlacierOpType.Gemm, Inputs = { "x", "w" }, Outputs = { "h" } });
graph.Nodes.Add(new GlacierNode { Name = "act", OpType = GlacierOpType.Relu, Inputs = { "h" }, Outputs = { "y" } });

using var thermal = new ManualThermalMonitor(EdgeThermalState.Nominal);
var options = new EdgeInferenceOptions(EdgePowerProfile.HighPerformance, WarmupRuns: 2, MemoryBudgetBytes: 64 * 1024 * 1024);
using var host = new EdgeInferenceHost(options: options, thermalMonitor: thermal);

host.LoadModel(GlacierOnnxEdgeRunner.Compile("mlp", graph), runWarmup: true);

float[] input = [2f, -4f, -1f, 3f];
float[] output = new float[2];
host.Infer("mlp", input, output); // 0 B steady-state allocation via ExecutionWorkspace
```

Know the hard boundaries of `GlacierOnnxEdgeRunner` and `EdgeInferenceHost` up front:
- **Single-input / single-output only:** `GlacierOnnxEdgeRunner` throws `InvalidOperationException` if `graph.Inputs.Count != 1` or `graph.Outputs.Count != 1`.
- **Strict precision routing:** `Infer` (`Float32`) supports `Float32` and `Float16` graphs; quantized `Int8` and `UInt8` graphs require `InferInt8` / `InferUInt8` and throw `NotSupportedException` if called via `Run(ReadOnlySpan<float>, ...)`.
- **Thermal throttling is immediate:** When `IThermalMonitor` transitions to `EdgeThermalState.Critical`, `EdgeInferenceHost` switches `PowerProfile` to `EdgePowerProfile.LowPower` and caps `EffectiveThreadCount` at `1`.
- **Bounded async queue:** `InferAsync` writes to a single-reader `Channel<T>` sized by `AsyncQueueCapacity` (`32` default), keeping the 120 Hz UI thread unblocked.

Verify the full portable test suite (`Hardware!=Gpu`) and security scan locally after edits:

```powershell
dotnet test Glacier.Mobile.slnx -c Release -p:NuGetAudit=false --filter "Hardware!=Gpu"
python ../scripts/security_check.py .
```
