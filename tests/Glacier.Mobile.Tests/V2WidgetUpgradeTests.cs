namespace Glacier.Mobile.Tests;

using System;
using System.Collections.Generic;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Core;
using Glacier.Mobile.Input;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Glacier.Mobile.UI.Text;
using Glacier.Polaris;
using Glacier.Polaris.Data;
using SkiaSharp;
using Xunit;

public sealed class V2WidgetUpgradeTests
{
    [Fact]
    public void StackLayout_InvisibleLeadingChild_DoesNotAddLeadingSpacing()
    {
        var hidden = new Label("Hidden") { Width = 100f, Height = 20f, IsVisible = false };
        var firstVisible = new Label("First") { Width = 100f, Height = 20f };
        var secondVisible = new Label("Second") { Width = 100f, Height = 20f };

        var col = new Column(spacing: 12f) { hidden, firstVisible, secondVisible };
        col.Measure(300f, 400f);
        col.Arrange(0f, 0f, 300f, 400f);

        Assert.Equal(52f, col.ActualHeight); // 20 + 12 + 20 (NOT 64!)
        Assert.Equal(0f, firstVisible.Y);
        Assert.Equal(32f, secondVisible.Y);
    }

    [Fact]
    public void FlexLayout_GridLayout_And_SafeAreaView_ArrangeCorrectly()
    {
        var flex = new FlexLayout { Direction = FlexDirection.Row, Gap = 10f, Width = 310f, Height = 40f };
        var a = new Button("A") { Width = 50f, Height = 40f };
        var b = new Button("B") { Height = 40f };
        flex.Add(a, grow: 0f);
        flex.Add(b, grow: 1f);
        flex.Measure(310f, 40f);
        flex.Arrange(0f, 0f, 310f, 40f);
        Assert.Equal(50f, a.ActualWidth);
        Assert.Equal(250f, b.ActualWidth, 1);

        var grid = new GridLayout { Width = 300f, Height = 200f, ColumnSpacing = 10f, RowSpacing = 10f };
        grid.ColumnDefinitions.Add(GridLength.Pixels(80f));
        grid.ColumnDefinitions.Add(GridLength.Star(1f));
        grid.RowDefinitions.Add(GridLength.Pixels(50f));
        grid.RowDefinitions.Add(GridLength.Star(1f));
        var g0 = new Label("TopLeft");
        var g1 = new Label("BottomFull");
        grid.Add(g0, row: 0, column: 0);
        grid.Add(g1, row: 1, column: 0, rowSpan: 1, columnSpan: 2);
        grid.Measure(300f, 200f);
        grid.Arrange(0f, 0f, 300f, 200f);
        Assert.Equal(80f, g0.ActualWidth);
        Assert.Equal(300f, g1.ActualWidth);
        Assert.Equal(140f, g1.ActualHeight);

        var safe = new SafeAreaView { Width = 393f, Height = 852f };
        var inner = new Label("SafeContent");
        safe.Content = inner;
        safe.ApplyDisplayMetrics(DisplayMetrics.DefaultPhoneSafeArea);
        safe.Measure(393f, 852f);
        safe.Arrange(0f, 0f, 393f, 852f);
        Assert.Equal(59f, inner.Y);
        Assert.Equal(852f - 59f - 34f, inner.ActualHeight);
    }

    [Fact]
    public void VirtualList_100kItems_RecyclesViewsWithZeroSteadyStateAllocation()
    {
        const int count = 100_000;
        var items = new string[count];
        for (int i = 0; i < count; i++) items[i] = $"Row #{i}";

        int createdViews = 0;
        var list = new VirtualList
        {
            Width = 393f,
            Height = 440f,
            Adapter = new DelegateVirtualListAdapter<string>(
                items,
                _ =>
                {
                    createdViews++;
                    return new Label { FontSize = 14f, Height = 44f };
                },
                (view, txt, _) => ((Label)view).Text = txt,
                fixedItemHeight: 44f)
        };

        using var compositor = new HeadlessCompositor(393, 440);
        compositor.BeginFrame();
        compositor.RenderTree(list, 393f, 440f);
        compositor.EndFrame();

        // 440px / 44px = 10 visible + overscan -> strictly bounded active views
        Assert.InRange(list.ActiveViewCount, 10, 16);

        // Pre-warm the scroll window (shapes glyphs into TextShaper LRU cache)
        for (int i = 0; i < 10; i++)
        {
            list.ScrollTo(0f, 4400f + i * 20f);
            compositor.BeginFrame();
            compositor.RenderTree(list, 393f, 440f);
            compositor.EndFrame();
        }

        int createdAfterWarmup = createdViews;

        // Steady-state scroll frames recycle pooled views with zero new views created and minimal Skia wrapper overhead
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            list.ScrollTo(0f, 4400f + (9 - i) * 20f);
            compositor.BeginFrame();
            compositor.RenderTree(list, 393f, 440f);
            compositor.EndFrame();
        }
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(createdAfterWarmup, createdViews);
        long bytesPerFrame = (b1 - b0) / 10;
        Assert.True(bytesPerFrame < 512, $"Expected < 512 B/frame across 14 recycled rows, got {bytesPerFrame} B/frame.");

        // Polaris zero-copy VirtualList adapter check
        using var f32 = new Float32Series("Temp", 100);
        for (int i = 0; i < 100; i++) f32[i] = 20f + i * 0.5f;
        using var df = new DataFrame([f32]);
        list.Adapter = new PolarisTableVirtualAdapter(df, "Temp");
        list.ScrollTo(0f, 0f);
        compositor.BeginFrame();
        compositor.RenderTree(list, 393f, 440f);
        compositor.EndFrame();
        Assert.InRange(list.ActiveViewCount, 10, 16);
    }

    [Fact]
    public void HarfBuzzTextShaper_MultiLineLabel_And_TextInputImeBridge_WorkCorrectly()
    {
        var shaped = TextShaper.ShapeSingleLine("Hello Glacier", Label.DefaultTypeface, 16f);
        Assert.True(shaped.Width > 40f);
        Assert.True(shaped.Baseline > 0f);
        Assert.Equal("Hello Glacier".Length + 1, shaped.CaretOffsets.Length);
        int idx = shaped.HitTestCluster(shaped.Width * 0.5f);
        Assert.InRange(idx, 2, 10);

        var multi = new Label("This is a long sentence that should wrap nicely across multiple lines on a mobile phone screen.")
        {
            Width = 140f,
            WordWrap = true,
            MaxLines = 3
        };
        multi.Measure(140f, 400f);
        Assert.True(multi.ActualHeight > 30f);

        using var ime = new HeadlessTextInputBridge();
        var input = new TextInput(hintText: "Enter name") { Width = 240f, Height = 44f, ImeBridge = ime };
        input.FocusAndShowIme();
        Assert.True(ime.IsImeVisible);

        ime.SimulateComposing("Gl");
        Assert.Equal("Gl", input.ComposingText);
        ime.SimulateCommit("Glacier");
        Assert.Equal("Glacier", input.Text);
        ime.SimulateBackspace();
        Assert.Equal("Glacie", input.Text);
        Assert.True(input.Undo());
        Assert.Equal("Glacier", input.Text);

        string? submitted = null;
        input.Submitted += (_, s) => submitted = s;
        ime.SimulateSubmit();
        Assert.Equal("Glacier", submitted);
    }

    [Fact]
    public void CoreWidgets_NavigationContainers_And_SemanticsTree_WorkCorrectly()
    {
        var sw = new Switch();
        var cb = new CheckBox();
        var slider = new Slider(0f, 100f, 25f) { Width = 200f };
        var bar = new ProgressBar(0.6f) { Width = 200f };
        var icon = new Icon(IconKind.Chart);
        var card = new Card(new Label("Card Content"));
        var tabs = new TabBar(new TabItem("Home"), new TabItem("Metrics", IconKind.Chart));
        var sheet = new BottomSheet { Content = new Label("Sheet Body") };
        var dialog = new ModalDialog("Alert", "Proceed?");

        sw.IsChecked = true;
        cb.IsChecked = true;
        slider.Value = 75f;
        tabs.SelectedIndex = 1;
        sheet.Open(animated: false);
        dialog.Show();

        Assert.True(sw.IsChecked);
        Assert.True(cb.IsChecked);
        Assert.Equal(75f, slider.Value);
        Assert.Equal(1, tabs.SelectedIndex);
        Assert.True(sheet.IsOpen);
        Assert.True(dialog.IsVisible);

        var root = new Column(8f) { sw, cb, slider, bar, icon, card, tabs, sheet, dialog };
        using var bridge = new HeadlessSemanticsBridge();
        using var app = new WidgetSemanticsApp(root) { SemanticsBridge = bridge };
        app.Start();
        app.Step(1f / 120f);

        Assert.NotNull(bridge.LatestTree);
        Assert.Contains(bridge.LatestTree!.Nodes, n => n.Role == SemanticsRole.Switch && (n.Flags & SemanticsFlags.Checked) != 0);
        Assert.Contains(bridge.LatestTree.Nodes, n => n.Role == SemanticsRole.Slider && n.Value == "75%");
        Assert.Contains(bridge.LatestTree.Nodes, n => n.Role == SemanticsRole.Tab && (n.Flags & SemanticsFlags.Selected) != 0);
    }

    private sealed class WidgetSemanticsApp : MobileApplication
    {
        private readonly MobileView _root;
        public WidgetSemanticsApp(MobileView root) => _root = root;
        protected override MobileView Build() => _root;
    }
}
