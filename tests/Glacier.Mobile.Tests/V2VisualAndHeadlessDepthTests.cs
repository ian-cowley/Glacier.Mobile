namespace Glacier.Mobile.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Core;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Input;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Glacier.Onnx.Ir;
using SkiaSharp;
using Xunit;

public sealed class V2VisualAndHeadlessDepthTests
{
    private static readonly Color4[] RowPalette =
    [
        new(210, 40, 40, 255),
        new(30, 180, 70, 255),
        new(35, 110, 225, 255)
    ];

    [Fact]
    public void HeadlessSwapchain_VirtualList_Recycling_PixelRegionsAndZeroAllocPerFrame()
    {
        const int totalItems = 100_000;
        const float rowHeight = 40f;
        const int viewW = 240;
        const int viewH = 200;

        string[] labels = new string[totalItems];
        for (int i = 0; i < totalItems; i++)
        {
            // Keep label text from a bounded set of 12 strings so TextShaper LRU stays warm across 100k rows.
            labels[i] = $"Row Group {i % 12:D2}";
        }

        int createdViews = 0;
        var list = new VirtualList
        {
            Width = viewW,
            Height = viewH,
            ShowScrollBars = false,
            OverscanItems = 2,
            Adapter = new DelegateVirtualListAdapter<string>(
                labels,
                createView: _ =>
                {
                    createdViews++;
                    return new Label
                    {
                        Width = viewW,
                        Height = rowHeight,
                        FontSize = 14f,
                        TextColor = Color4.White,
                        Padding = new Thickness(12f, 10f)
                    };
                },
                bindView: (view, text, index) =>
                {
                    var lbl = (Label)view;
                    lbl.Text = text;
                    lbl.BackgroundColor = RowPalette[index % RowPalette.Length];
                },
                fixedItemHeight: rowHeight)
        };

        using var swapchain = new HeadlessSwapchain(viewW, viewH, densityScale: 1.0f, bufferCount: 2);
        using var compositor = new HeadlessCompositor(swapchain);

        compositor.BeginFrame();
        compositor.RenderTree(list, viewW, viewH);
        compositor.EndFrame();

        // 200px / 40px = 5 visible rows + up to 2 overscan rows -> strictly bounded view pool
        Assert.InRange(list.ActiveViewCount, 5, 9);

        SKBitmap front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(4, 20), RowPalette[0], tolerance: 2);
        AssertRgbNear(front.GetPixel(4, 60), RowPalette[1], tolerance: 2);
        AssertRgbNear(front.GetPixel(4, 100), RowPalette[2], tolerance: 2);

        // Verify HarfBuzz glyph ink rendered visibly on top of row 0's red background.
        bool foundWhiteGlyphPixel = HasPixelMatching(
            front, 12, 6, 150, 34,
            c => c.Red > 200 && c.Green > 200 && c.Blue > 200);
        Assert.True(foundWhiteGlyphPixel, "Expected visible white glyph pixels inside VirtualList row 0.");

        // Jump to row 1000 (1000 % 3 == 1 -> green, 1001 -> blue, 1002 -> red)
        list.ScrollTo(0f, 1000 * rowHeight);
        compositor.BeginFrame();
        compositor.RenderTree(list, viewW, viewH);
        compositor.EndFrame();

        front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(4, 20), RowPalette[1], tolerance: 2);
        AssertRgbNear(front.GetPixel(4, 60), RowPalette[2], tolerance: 2);
        AssertRgbNear(front.GetPixel(4, 100), RowPalette[0], tolerance: 2);

        // Pre-warm recycling window across rows 2000..2008 so view pools and TextShaper LRU are populated.
        for (int step = 0; step <= 8; step++)
        {
            list.ScrollTo(0f, (2000 + step) * rowHeight);
            compositor.BeginFrame();
            compositor.RenderTree(list, viewW, viewH);
            compositor.EndFrame();
        }
        for (int step = 8; step >= 0; step--)
        {
            list.ScrollTo(0f, (2000 + step) * rowHeight);
            compositor.BeginFrame();
            compositor.RenderTree(list, viewW, viewH);
            compositor.EndFrame();
        }

        int createdAfterWarmup = createdViews;
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 1; step <= 8; step++)
        {
            list.ScrollTo(0f, (2000 + step) * rowHeight);
            compositor.BeginFrame();
            compositor.RenderTree(list, viewW, viewH);
            compositor.EndFrame();
        }
        long bytesAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(createdAfterWarmup, createdViews);
        Assert.Equal(0L, bytesAfter - bytesBefore);
    }

    private sealed class SlopArenaTestApp : MobileApplication
    {
        public ScrollView Scroll { get; private set; } = null!;
        public Button TopButton { get; private set; } = null!;
        public Button MidButton { get; private set; } = null!;
        public int TopClicks { get; private set; }
        public int MidClicks { get; private set; }

        public SlopArenaTestApp(DisplayMetrics metrics, ICompositor compositor)
            : base(metrics, compositor) { }

        protected override MobileView Build()
        {
            TopButton = new Button("Top", () => TopClicks++)
            {
                Width = 300f,
                Height = 80f,
                CornerRadius = 0f,
                BackgroundColor = new Color4(40, 120, 220, 255)
            };
            MidButton = new Button("Mid", () => MidClicks++)
            {
                Width = 300f,
                Height = 80f,
                CornerRadius = 0f,
                BackgroundColor = new Color4(210, 70, 70, 255)
            };
            var tail = new Label("Tail")
            {
                Width = 300f,
                Height = 400f,
                BackgroundColor = new Color4(30, 170, 90, 255)
            };

            Scroll = new ScrollView
            {
                Width = 300f,
                Height = 240f,
                ShowScrollBars = false,
                Content = new Column(spacing: 0f) { TopButton, MidButton, tail }
            };
            return new Screen("Arena") { Content = Scroll };
        }
    }

    [Fact]
    public void HeadlessSwapchain_GestureArena_TapVsPanSlop_DisambiguationAndPixels()
    {
        using var swapchain = new HeadlessSwapchain(300, 240, densityScale: 1.0f);
        var compositor = new HeadlessCompositor(swapchain);
        var metrics = new DisplayMetrics { Width = 300f, Height = 240f, ScaleFactor = 1.0f };
        using var app = new SlopArenaTestApp(metrics, compositor);

        app.Start();
        app.Step(1f / 120f);

        SKBitmap front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(15, 15), new Color4(40, 120, 220, 255), tolerance: 2);

        long t0 = 1_000_000L;
        long dt = Stopwatch.Frequency / 120;

        // 1. Touch down on TopButton darkens its background (-24 RGB) while GestureArena stays undecided.
        app.DispatchTouch(new TouchEvent(t0, 0, 150f, 40f, TouchPhase.Began));
        app.Step(1f / 120f);
        front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(15, 15), new Color4(16, 96, 196, 255), tolerance: 2);

        // 2. Micro-jitter (dx=3, dy=4 -> distance 5dp < 8dp DefaultTouchSlopDp) keeps Tap alive and prevents Pan.
        app.DispatchTouch(new TouchEvent(t0 + dt, 0, 153f, 44f, TouchPhase.Moved));
        Assert.Null(app.Arena.GetWinner(0));
        app.DispatchTouch(new TouchEvent(t0 + 2 * dt, 0, 153f, 44f, TouchPhase.Ended));
        app.Step(1f / 120f);

        Assert.Equal(1, app.TopClicks);
        Assert.Equal(0f, app.Scroll.ScrollOffsetY);
        front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(15, 15), new Color4(40, 120, 220, 255), tolerance: 2);

        // 3. Drag crossing 8dp slop from TopButton claims GestureArena for PanGestureRecognizer and cancels Tap.
        app.DispatchTouch(new TouchEvent(t0 + 3 * dt, 0, 150f, 40f, TouchPhase.Began));
        app.DispatchTouch(new TouchEvent(t0 + 4 * dt, 0, 150f, 28f, TouchPhase.Moved)); // dy = -12dp >= 8dp
        Assert.IsType<PanGestureRecognizer>(app.Arena.GetWinner(0));

        // Complete 90dp upward drag and pause before lifting so MidButton (initially y=[80..160)) sits at y=15.
        app.DispatchTouch(new TouchEvent(t0 + 5 * dt, 0, 150f, -50f, TouchPhase.Moved));
        app.DispatchTouch(new TouchEvent(t0 + 6 * dt, 0, 150f, -50f, TouchPhase.Moved)); // zero terminal velocity
        app.DispatchTouch(new TouchEvent(t0 + 7 * dt, 0, 150f, -50f, TouchPhase.Ended));
        app.Step(1f / 120f);

        Assert.Equal(1, app.TopClicks);
        Assert.Equal(0, app.MidClicks);
        Assert.Equal(90f, app.Scroll.ScrollOffsetY, precision: 1);

        front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(15, 15), new Color4(210, 70, 70, 255), tolerance: 2);
    }

    [Fact]
    public void HeadlessSwapchain_TextInputAndIme_CaretBlinkSelectionComposingAndPasswordMask()
    {
        const int w = 320;
        const int h = 100;
        var bg = new Color4(20, 24, 32, 255);
        var unfocusedBorder = new Color4(80, 90, 105, 255);
        var focusedBorder = new Color4(0, 220, 255, 255);

        using var ime = new HeadlessTextInputBridge();
        var input = new TextInput(hintText: "Token")
        {
            Width = 280f,
            Height = 44f,
            CornerRadius = 0f,
            BackgroundColor = bg,
            BorderColor = unfocusedBorder,
            FocusedBorderColor = focusedBorder,
            ImeBridge = ime
        };

        using var swapchain = new HeadlessSwapchain(w, h, densityScale: 1.0f);
        using var compositor = new HeadlessCompositor(swapchain);

        // Unfocused render: unfocused border color and hint text pixels
        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();

        SKBitmap front = swapchain.GetCurrentFrontBitmap();
        // 1px antialiased border stroke centered at Y=0 blends 50% BorderColor(80,90,105) over bg(20,24,32).
        SKColor unfocusedEdge = front.GetPixel(140, 0);
        Assert.InRange(unfocusedEdge.Red, 45, 55);
        Assert.InRange(unfocusedEdge.Green, 52, 62);
        Assert.InRange(unfocusedEdge.Blue, 63, 73);
        bool hasHintGlyph = HasPixelMatching(
            front, 10, 8, 120, 36,
            c => c.Red > 90 && c.Green > 100 && c.Blue > 110);
        Assert.True(hasHintGlyph, "Expected hint text pixels inside unfocused TextInput.");

        // Tap inside TextInput focuses control and shows IME
        input.ProcessTouch(new TouchEvent(0, 20f, 22f, TouchPhase.Began));
        input.ProcessTouch(new TouchEvent(0, 20f, 22f, TouchPhase.Ended));
        Assert.True(input.IsFocused);
        Assert.True(ime.IsImeVisible);
        Assert.Equal(2f, ime.CursorRect.W);

        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();

        front = swapchain.GetCurrentFrontBitmap();
        // 1.75px antialiased focused border stroke switches edge pixel to cyan FocusedBorderColor(0, 220, 255).
        SKColor focusedEdge = front.GetPixel(140, 0);
        Assert.InRange(focusedEdge.Red, 0, 10);
        Assert.InRange(focusedEdge.Green, 175, 225);
        Assert.InRange(focusedEdge.Blue, 200, 255);
        bool hasCaret = HasPixelMatching(
            front, 10, 10, 18, 34,
            c => c.Red == 0 && c.Green >= 215 && c.Blue >= 250);
        Assert.True(hasCaret, "Expected cyan caret bar when focused and caret visible.");

        // Caret blink hides caret after >= 0.53s, then shows it again on next cycle
        input.Update(0.54f);
        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();
        front = swapchain.GetCurrentFrontBitmap();
        bool caretAfterHide = HasPixelMatching(
            front, 10, 10, 18, 34,
            c => c.Red == 0 && c.Green >= 215 && c.Blue >= 250);
        Assert.False(caretAfterHide, "Expected caret bar to blink off after 0.54s.");

        input.Update(0.54f);
        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();
        front = swapchain.GetCurrentFrontBitmap();
        Assert.True(HasPixelMatching(front, 10, 10, 18, 34, c => c.Red == 0 && c.Green >= 215 && c.Blue >= 250));

        // IME composing, commit, selection highlight, selection replacement, backspace, and undo
        ime.SimulateComposing("gl");
        Assert.Equal("gl", input.ComposingText);
        ime.SimulateCommit("Glacier");
        Assert.Equal("Glacier", input.Text);
        Assert.Equal(string.Empty, input.ComposingText);

        input.SetSelection(1, 5); // "laci"
        Assert.Equal((1, 5), (ime.SelectionStart, ime.SelectionEnd));
        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();
        front = swapchain.GetCurrentFrontBitmap();
        // Selection fill is rgba(50, 180, 255, 80) over bg(20, 24, 32) -> blue significantly exceeds red
        bool hasSelectionHighlight = HasPixelMatching(
            front, 12, 10, 100, 34,
            c => c.Blue > c.Red + 45 && c.Green > c.Red + 20);
        Assert.True(hasSelectionHighlight, "Expected selection highlight rectangle pixels.");

        ime.SimulateCommit("X");
        Assert.Equal("GXer", input.Text);
        ime.SimulateBackspace();
        Assert.Equal("Ger", input.Text);
        Assert.True(input.Undo());
        Assert.Equal("GXer", input.Text);
        Assert.True(input.Undo());
        Assert.Equal("Glacier", input.Text);

        // Password mode renders glyphs visually while hiding text value from Accessibility SemanticsTree
        input.IsPassword = true;
        compositor.BeginFrame();
        compositor.RenderTree(input, w, h);
        compositor.EndFrame();
        front = swapchain.GetCurrentFrontBitmap();
        Assert.True(HasPixelMatching(front, 12, 10, 100, 34, c => c.Red > 180 && c.Green > 180 && c.Blue > 180));

        var semBuilder = new SemanticsTreeBuilder();
        input.CollectSemantics(semBuilder, parentId: 0);
        var semTree = semBuilder.Build();
        var semNode = Assert.Single(semTree.Nodes);
        Assert.True((semNode.Flags & SemanticsFlags.Password) != 0);
        Assert.Equal(string.Empty, semNode.Value);

        input.Unfocus();
        Assert.False(input.IsFocused);
        Assert.False(ime.IsImeVisible);
    }

    [Fact]
    public void HeadlessSwapchain_SafeAreaView_InsetsKeyboardAndOrientationResizePixels()
    {
        var barBg = new Color4(12, 14, 18, 255);
        var contentBg = new Color4(20, 200, 120, 255);

        var safe = new SafeAreaView
        {
            BackgroundColor = barBg,
            Content = new Label("Safe") { BackgroundColor = contentBg }
        };

        using var swapchain = new HeadlessSwapchain(393, 852, densityScale: 3.0f);
        using var compositor = new HeadlessCompositor(swapchain);

        var withIme = DisplayMetrics.DefaultPhoneSafeArea with
        {
            ImeInsets = new Thickness(0f, 0f, 0f, 280f),
            Orientation = DisplayOrientation.Portrait
        };
        safe.ApplyDisplayMetrics(withIme);

        compositor.BeginFrame();
        compositor.RenderTree(safe, 393f, 852f);
        compositor.EndFrame();

        SKBitmap front = swapchain.GetCurrentFrontBitmap();
        // Top status/notch inset (0..59) remains safe-area background
        AssertRgbNear(front.GetPixel(200, 25), barBg, tolerance: 2);
        // Safe interior renders child content color
        AssertRgbNear(front.GetPixel(200, 120), contentBg, tolerance: 2);
        // Bottom IME keyboard zone (852 - 280 = 572..852) remains safe-area background
        AssertRgbNear(front.GetPixel(200, 620), barBg, tolerance: 2);

        // Disabling IME insets extends content down to hardware home-indicator inset (852 - 34 = 818)
        safe.IncludeImeInsets = false;
        safe.ApplyDisplayMetrics(withIme);
        compositor.BeginFrame();
        compositor.RenderTree(safe, 393f, 852f);
        compositor.EndFrame();

        front = swapchain.GetCurrentFrontBitmap();
        AssertRgbNear(front.GetPixel(200, 620), contentBg, tolerance: 2);
        AssertRgbNear(front.GetPixel(200, 835), barBg, tolerance: 2);

        // MobileApplication.UpdateDisplayMetrics resizes backing swapchain for landscape rotation
        var landscapeSwapchain = new HeadlessSwapchain(393, 852, densityScale: 3.0f);
        var landscapeCompositor = new HeadlessCompositor(landscapeSwapchain);
        using var app = new SafeAreaResizeApp(DisplayMetrics.DefaultPhoneSafeArea, landscapeCompositor);
        app.Start();
        app.Step(1f / 120f);

        var tabletLandscape = DisplayMetrics.DefaultTablet with
        {
            Width = 1194f,
            Height = 834f,
            Orientation = DisplayOrientation.LandscapeLeft
        };
        app.UpdateDisplayMetrics(tabletLandscape);
        app.Step(1f / 120f);

        Assert.Equal(1194, landscapeSwapchain.Width);
        Assert.Equal(834, landscapeSwapchain.Height);
        Assert.Equal(1194, landscapeSwapchain.GetCurrentFrontBitmap().Width);
        Assert.Equal(834, landscapeSwapchain.GetCurrentFrontBitmap().Height);
    }

    private sealed class SafeAreaResizeApp : MobileApplication
    {
        public SafeAreaView Safe { get; private set; } = null!;

        public SafeAreaResizeApp(DisplayMetrics metrics, ICompositor compositor)
            : base(metrics, compositor) { }

        protected override MobileView Build()
        {
            Safe = new SafeAreaView
            {
                BackgroundColor = Color4.DarkBackground,
                Content = new Label("Landscape") { BackgroundColor = Color4.GlacierBlue }
            };
            Safe.ApplyDisplayMetrics(Metrics);
            return Safe;
        }
    }

    [Fact]
    public void SemanticsTree_TalkBackAndVoiceOver_VerifiesRolesFlagsBoundsAndHitTest()
    {
        var header = new Header("System Controls");
        var secretInput = new TextInput("hunter2", "API Key")
        {
            IsPassword = true,
            AccessibilityLabel = "API Key",
            AccessibilityHint = "Enter secret token",
            Width = 300f,
            Height = 44f
        };
        var liveSwitch = new Glacier.Mobile.UI.Controls.Switch(isChecked: true)
        {
            AccessibilityLabel = "Live Stream",
            AccessibilityHint = "Toggles telemetry"
        };
        var autoSave = new CheckBox(isChecked: false)
        {
            AccessibilityLabel = "Auto Save"
        };
        var gainSlider = new Slider(0f, 100f, 60f)
        {
            Width = 300f,
            AccessibilityLabel = "Gain"
        };
        var syncBar = new ProgressBar(0.4f)
        {
            Width = 300f,
            AccessibilityLabel = "Sync Progress"
        };
        var hiddenButton = new Button("Hidden Action") { IsVisible = false };
        var disabledButton = new Button("Locked Action") { IsEnabled = false };
        var tabs = new TabBar(new TabItem("Overview"), new TabItem("Alerts"))
        {
            Width = 300f,
            SelectedIndex = 1
        };

        var root = new Column(spacing: 8f)
        {
            header,
            secretInput,
            liveSwitch,
            autoSave,
            gainSlider,
            syncBar,
            hiddenButton,
            disabledButton,
            tabs
        };

        using var bridge = new HeadlessSemanticsBridge();
        using var app = new SemanticsHostApp(root) { SemanticsBridge = bridge };
        app.Start();
        app.Step(1f / 120f);

        SemanticsTree? tree = bridge.LatestTree;
        Assert.NotNull(tree);

        Assert.Contains(tree!.Nodes, n => n.Role == SemanticsRole.Header && n.Label == "System Controls");
        Assert.DoesNotContain(tree.Nodes, n => n.Label == "Hidden Action");

        var textNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.TextField);
        Assert.Equal("API Key", textNode.Label);
        Assert.Equal("Enter secret token", textNode.Hint);
        Assert.Equal(string.Empty, textNode.Value); // password value redacted
        Assert.True((textNode.Flags & (SemanticsFlags.Editable | SemanticsFlags.Focusable | SemanticsFlags.Password | SemanticsFlags.Enabled)) != 0);
        Assert.True((textNode.Actions & (SemanticsActions.Tap | SemanticsActions.SetText | SemanticsActions.Focus)) != 0);

        var switchNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.Switch);
        Assert.Equal("Live Stream", switchNode.Label);
        Assert.Equal("On", switchNode.Value);
        Assert.True((switchNode.Flags & SemanticsFlags.Checked) != 0);

        var checkNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.CheckBox);
        Assert.Equal("Auto Save", checkNode.Label);
        Assert.Equal("Unchecked", checkNode.Value);
        Assert.Equal(SemanticsFlags.None, checkNode.Flags & SemanticsFlags.Checked);

        var sliderNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.Slider);
        Assert.Equal("60%", sliderNode.Value);
        Assert.True((sliderNode.Actions & (SemanticsActions.Increase | SemanticsActions.Decrease)) != 0);

        var progressNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.ProgressBar);
        Assert.Equal("40%", progressNode.Value);

        var disabledBtnNode = Assert.Single(tree.Nodes, n => n.Role == SemanticsRole.Button && n.Label == "Locked Action");
        Assert.Equal(SemanticsFlags.None, disabledBtnNode.Flags & SemanticsFlags.Enabled);

        var tabNodes = new List<SemanticsNode>();
        foreach (var n in tree.Nodes)
        {
            if (n.Role == SemanticsRole.Tab) tabNodes.Add(n);
        }
        Assert.Equal(2, tabNodes.Count);
        Assert.Equal(SemanticsFlags.None, tabNodes[0].Flags & SemanticsFlags.Selected);
        Assert.True((tabNodes[1].Flags & SemanticsFlags.Selected) != 0);

        // SemanticsTree.HitTest resolves exact bounds for TalkBack/VoiceOver touch exploration
        var hitSlider = tree.HitTest(
            sliderNode.Bounds.X + sliderNode.Bounds.Width * 0.5f,
            sliderNode.Bounds.Y + sliderNode.Bounds.Height * 0.5f);
        Assert.NotNull(hitSlider);
        Assert.Equal(SemanticsRole.Slider, hitSlider!.Role);

        Assert.Null(tree.HitTest(-50f, -50f));

        bridge.Announce("Settings saved");
        Assert.Single(bridge.Announcements, "Settings saved");
    }

    private sealed class SemanticsHostApp : MobileApplication
    {
        private readonly MobileView _root;
        public SemanticsHostApp(MobileView root) => _root = root;
        protected override MobileView Build() => _root;
    }

    [Fact]
    public async Task GlacierOnnxEdgeRunner_BoundaryCases_MultiIoRejectionPrecisionMismatchAndCancellation()
    {
        // 1. Multi-input graph must throw InvalidOperationException
        using var multiInGraph = new GlacierGraph { Name = "multi_in" };
        multiInGraph.Inputs.Add(new GlacierValueInfo { Name = "a", DataType = GlacierDataType.Float32, Shape = [1, 2] });
        multiInGraph.Inputs.Add(new GlacierValueInfo { Name = "b", DataType = GlacierDataType.Float32, Shape = [1, 2] });
        multiInGraph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float32, Shape = [1, 2] });
        multiInGraph.Nodes.Add(new GlacierNode { Name = "add", OpType = GlacierOpType.Add, Inputs = { "a", "b" }, Outputs = { "y" } });
        Assert.Throws<InvalidOperationException>(() => GlacierOnnxEdgeRunner.Compile("multi_in", multiInGraph));

        // 2. Float32 Relu model boundary checks: length mismatch, wrong typed entrypoints, duplicate load, missing id
        using var f32Graph = new GlacierGraph { Name = "f32_relu" };
        f32Graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Float32, Shape = [1, 4] });
        f32Graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float32, Shape = [1, 4] });
        f32Graph.Nodes.Add(new GlacierNode { Name = "relu", OpType = GlacierOpType.Relu, Inputs = { "x" }, Outputs = { "y" } });

        var f32Runner = GlacierOnnxEdgeRunner.Compile("f32_relu", f32Graph);
        Assert.Equal(EdgeTensorPrecision.Float32, f32Runner.InputPrecision);
        Assert.Equal(EdgeTensorPrecision.Float32, f32Runner.OutputPrecision);

        Assert.Throws<ArgumentException>(() => f32Runner.Run(new float[3], new float[4]));
        Assert.Throws<ArgumentException>(() => f32Runner.Run(new float[4], new float[2]));
        Assert.Throws<NotSupportedException>(() => f32Runner.RunHalf(new Half[4], new Half[4]));
        Assert.Throws<NotSupportedException>(() => f32Runner.RunInt8(new sbyte[4], new sbyte[4]));
        Assert.Throws<NotSupportedException>(() => f32Runner.RunUInt8(new byte[4], new byte[4]));

        // 3. Int8 and UInt8 runner execution + rejecting direct float Run()
        using var int8Graph = new GlacierGraph { Name = "i8_id" };
        int8Graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Int8, Shape = [1, 4] });
        int8Graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Int8, Shape = [1, 4] });
        int8Graph.Nodes.Add(new GlacierNode { Name = "id", OpType = GlacierOpType.Identity, Inputs = { "x" }, Outputs = { "y" } });

        using var int8Runner = GlacierOnnxEdgeRunner.Compile("i8_id", int8Graph);
        Assert.Equal(EdgeTensorPrecision.Int8, int8Runner.InputPrecision);
        Assert.Throws<NotSupportedException>(() => int8Runner.Run(new float[4], new float[4]));

        using var uint8Graph = new GlacierGraph { Name = "u8_id" };
        uint8Graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.UInt8, Shape = [1, 4] });
        uint8Graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.UInt8, Shape = [1, 4] });
        uint8Graph.Nodes.Add(new GlacierNode { Name = "id", OpType = GlacierOpType.Identity, Inputs = { "x" }, Outputs = { "y" } });

        using var uint8Runner = GlacierOnnxEdgeRunner.Compile("u8_id", uint8Graph);
        Assert.Equal(EdgeTensorPrecision.UInt8, uint8Runner.InputPrecision);
        Assert.Throws<NotSupportedException>(() => uint8Runner.Run(new float[4], new float[4]));

        using var thermal = new ManualThermalMonitor(EdgeThermalState.Nominal);
        var opts = new EdgeInferenceOptions(EdgePowerProfile.HighPerformance, WarmupRuns: 1, MemoryBudgetBytes: 64 * 1024 * 1024);
        using var host = new EdgeInferenceHost(options: opts, thermalMonitor: thermal);

        host.LoadModel(f32Runner, runWarmup: true);
        host.LoadModel(int8Runner, runWarmup: false);
        host.LoadModel(uint8Runner, runWarmup: false);

        sbyte[] i8In = [-12, 0, 7, 127];
        sbyte[] i8Out = new sbyte[4];
        host.InferInt8("i8_id", i8In, i8Out);
        Assert.Equal(i8In, i8Out);

        byte[] u8In = [0, 42, 128, 255];
        byte[] u8Out = new byte[4];
        host.InferUInt8("u8_id", u8In, u8Out);
        Assert.Equal(u8In, u8Out);

        // Duplicate model registration throws
        using var dupRunner = GlacierOnnxEdgeRunner.Compile("f32_relu", f32Graph);
        Assert.Throws<InvalidOperationException>(() => host.LoadModel(dupRunner, runWarmup: false));

        // Unknown model and invalid batch sizes throw
        Assert.Throws<KeyNotFoundException>(() => host.Infer("missing", new float[4], new float[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => host.InferBatch("f32_relu", new float[4], new float[4], batchSize: 0));
        Assert.Throws<ArgumentException>(() => host.InferBatch("f32_relu", new float[4], new float[8], batchSize: 2));

        // Pre-cancelled InferAsync must cancel cleanly
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => host.InferAsync("f32_relu", new float[4], new float[4], cts.Token).AsTask());

        // Thermal state transition Critical -> Serious -> Nominal restores profiles cleanly
        int highPerfThreads = host.EffectiveThreadCount;
        thermal.SetThermalState(EdgeThermalState.Critical);
        Assert.Equal(EdgePowerProfile.LowPower, host.PowerProfile);
        Assert.Equal(1, host.EffectiveThreadCount);

        thermal.SetThermalState(EdgeThermalState.Serious);
        Assert.Equal(EdgePowerProfile.Balanced, host.PowerProfile);

        thermal.SetThermalState(EdgeThermalState.Nominal);
        Assert.Equal(EdgePowerProfile.HighPerformance, host.PowerProfile);
        Assert.Equal(highPerfThreads, host.EffectiveThreadCount);

        // Unloading disposes runner and rejects subsequent direct calls
        Assert.True(host.UnloadModel("f32_relu"));
        Assert.False(host.UnloadModel("f32_relu"));
        Assert.Throws<ObjectDisposedException>(() => f32Runner.Run(new float[4], new float[4]));
    }

    private static void AssertRgbNear(SKColor actual, Color4 expected, int tolerance)
    {
        Assert.InRange(actual.Red, expected.R - tolerance, expected.R + tolerance);
        Assert.InRange(actual.Green, expected.G - tolerance, expected.G + tolerance);
        Assert.InRange(actual.Blue, expected.B - tolerance, expected.B + tolerance);
        Assert.Equal(expected.A, actual.Alpha);
    }

    private static bool HasPixelMatching(SKBitmap bmp, int x0, int y0, int x1, int y1, Func<SKColor, bool> predicate)
    {
        int minX = Math.Clamp(x0, 0, bmp.Width - 1);
        int maxX = Math.Clamp(x1, 0, bmp.Width - 1);
        int minY = Math.Clamp(y0, 0, bmp.Height - 1);
        int maxY = Math.Clamp(y1, 0, bmp.Height - 1);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if (predicate(bmp.GetPixel(x, y)))
                    return true;
            }
        }
        return false;
    }
}
