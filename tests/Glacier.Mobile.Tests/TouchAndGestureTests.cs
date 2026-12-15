namespace Glacier.Mobile.Tests;

using System;
using Glacier.Mobile.Input;
using Xunit;

public class TouchAndGestureTests
{
    [Fact]
    public void TouchEvent_And_Snapshot_PreserveCoordinates()
    {
        var touch = new TouchEvent(1, 150.5f, 250.5f, TouchPhase.Began);
        Assert.Equal(1, touch.PointerId);
        Assert.Equal(150.5f, touch.X);
        Assert.Equal(250.5f, touch.Y);
        Assert.Equal(TouchPhase.Began, touch.Phase);

        var snapshot = new TouchSnapshot(in touch);
        Assert.Equal(touch.Timestamp, snapshot.Timestamp);
        Assert.Equal(1, snapshot.PointerId);
        Assert.Equal(150.5f, snapshot.X);
        Assert.Equal(250.5f, snapshot.Y);
        Assert.Equal(TouchPhase.Began, snapshot.Phase);
    }

    [Fact]
    public void GestureKernels_ApplyInertiaDamping_DecaysAndClampsEpsilon()
    {
        Span<float> velocities = stackalloc float[8]
        {
            100f, -50f, 20f, -10f, 0.005f, -0.0005f, 0.0001f, 0f
        };

        GestureKernels.ApplyInertiaDamping(velocities, 0.5f);

        Assert.Equal(50f, velocities[0], 2);
        Assert.Equal(-25f, velocities[1], 2);
        Assert.Equal(10f, velocities[2], 2);
        Assert.Equal(-5f, velocities[3], 2);
        // Subnormal values (< 0.001f) clamped to zero
        Assert.Equal(0f, velocities[5]);
        Assert.Equal(0f, velocities[6]);
        Assert.Equal(0f, velocities[7]);
    }

    [Fact]
    public void GestureKernels_ApplyInertiaDamping_N1_DecaysAndClamps()
    {
        Span<float> vel1 = stackalloc float[1] { 120.0f };
        GestureKernels.ApplyInertiaDamping(vel1, 0.8f);
        Assert.Equal(96.0f, vel1[0], 2);

        Span<float> velSubnormal = stackalloc float[1] { 0.0005f };
        GestureKernels.ApplyInertiaDamping(velSubnormal, 0.8f);
        Assert.Equal(0.0f, velSubnormal[0]);
    }

    [Fact]
    public void GestureKernels_ApplyInertiaDamping_N2_DecaysAndClamps()
    {
        Span<float> vel2 = stackalloc float[2] { 200.0f, -150.0f };
        GestureKernels.ApplyInertiaDamping(vel2, 0.5f);
        Assert.Equal(100.0f, vel2[0], 2);
        Assert.Equal(-75.0f, vel2[1], 2);

        Span<float> velSub = stackalloc float[2] { 0.0008f, -0.0002f };
        GestureKernels.ApplyInertiaDamping(velSub, 0.5f);
        Assert.Equal(0.0f, velSub[0]);
        Assert.Equal(0.0f, velSub[1]);
    }

    [Fact]
    public void GestureKernels_ApplyInertiaDamping_N4_DecaysAndClamps()
    {
        Span<float> vel4 = stackalloc float[4] { 100.0f, -200.0f, 0.0004f, -50.0f };
        GestureKernels.ApplyInertiaDamping(vel4, 0.5f);
        Assert.Equal(50.0f, vel4[0], 2);
        Assert.Equal(-100.0f, vel4[1], 2);
        Assert.Equal(0.0f, vel4[2]);
        Assert.Equal(-25.0f, vel4[3], 2);
    }

    [Fact]
    public void PanGestureRecognizer_TracksTranslationAndVelocity()
    {
        var pan = new PanGestureRecognizer();
        Assert.Equal(GestureState.Possible, pan.State);
        Assert.Equal(PanGestureRecognizer.DefaultTouchSlopDp, pan.TouchSlop);

        // 1. Began remains Possible until 8dp touch slop is exceeded
        pan.ProcessTouch(new TouchEvent(0, 100f, 100f, TouchPhase.Began));
        Assert.Equal(GestureState.Possible, pan.State);
        pan.ProcessTouch(new TouchEvent(0, 103f, 102f, TouchPhase.Moved));
        Assert.Equal(GestureState.Possible, pan.State);

        // 2. Crossing 8dp slop triggers Began, subsequent moves emit Changed
        pan.ProcessTouch(new TouchEvent(0, 150f, 80f, TouchPhase.Moved));
        Assert.Equal(GestureState.Began, pan.State);
        Assert.Equal(50f, pan.TranslationX);
        Assert.Equal(-20f, pan.TranslationY);

        pan.ProcessTouch(new TouchEvent(0, 155f, 78f, TouchPhase.Moved));
        Assert.Equal(GestureState.Changed, pan.State);

        // 3. Ended
        pan.ProcessTouch(new TouchEvent(0, 160f, 75f, TouchPhase.Ended));
        Assert.Equal(GestureState.Ended, pan.State);
        Assert.Equal(60f, pan.TranslationX);
        Assert.Equal(-25f, pan.TranslationY);
    }

    [Fact]
    public void PinchGestureRecognizer_TracksScale()
    {
        var pinch = new PinchGestureRecognizer();

        // Pointer 0 begins at (100, 100)
        pinch.ProcessTouch(new TouchEvent(0, 100f, 100f, TouchPhase.Began));
        Assert.Equal(GestureState.Possible, pinch.State);

        // Pointer 1 begins at (200, 100) -> initial distance = 100
        pinch.ProcessTouch(new TouchEvent(1, 200f, 100f, TouchPhase.Began));
        Assert.Equal(GestureState.Began, pinch.State);
        Assert.Equal(1.0f, pinch.Scale);

        // Pointer 1 moves to (300, 100) -> distance = 200 -> Scale = 2.0, DeltaScale = 2.0
        pinch.ProcessTouch(new TouchEvent(1, 300f, 100f, TouchPhase.Moved));
        Assert.Equal(GestureState.Changed, pinch.State);
        Assert.Equal(2.0f, pinch.Scale, 2);
        Assert.Equal(2.0f, pinch.DeltaScale, 2);

        // Pointer 1 moves to (400, 100) -> distance = 300 -> Scale = 3.0, DeltaScale = 3.0 / 2.0 = 1.5
        pinch.ProcessTouch(new TouchEvent(1, 400f, 100f, TouchPhase.Moved));
        Assert.Equal(3.0f, pinch.Scale, 2);
        Assert.Equal(1.5f, pinch.DeltaScale, 2);

        // Pointer 1 ends
        pinch.ProcessTouch(new TouchEvent(1, 400f, 100f, TouchPhase.Ended));
        Assert.Equal(GestureState.Ended, pinch.State);
    }

    [Fact]
    public void TapGestureRecognizer_InvokesTapped()
    {
        var tap = new TapGestureRecognizer();
        bool wasTapped = false;
        tap.Tapped += () => wasTapped = true;

        tap.ProcessTouch(new TouchEvent(0, 50f, 50f, TouchPhase.Began));
        tap.ProcessTouch(new TouchEvent(0, 52f, 51f, TouchPhase.Ended));

        Assert.True(wasTapped);
        Assert.Equal(GestureState.Ended, tap.State);
    }

    [Fact]
    public void TouchDispatcher_DistributesToRegisteredRecognizers()
    {
        var dispatcher = new TouchDispatcher();
        var tap = new TapGestureRecognizer();
        bool tapped = false;
        tap.Tapped += () => tapped = true;

        dispatcher.RegisterRecognizer(tap);

        dispatcher.Dispatch(new TouchEvent(0, 10f, 10f, TouchPhase.Began));
        dispatcher.Dispatch(new TouchEvent(0, 10f, 10f, TouchPhase.Ended));

        Assert.True(tapped);
    }

    [Fact]
    public void TouchSnapshot_And_TouchEvent_Natural32ByteAlignment()
    {
        Assert.Equal(32, System.Runtime.CompilerServices.Unsafe.SizeOf<TouchSnapshot>());
        Assert.Equal(32, System.Runtime.InteropServices.Marshal.SizeOf<TouchSnapshot>());
        Assert.Equal(32, System.Runtime.CompilerServices.Unsafe.SizeOf<TouchEvent>());
    }

    [Fact]
    public void TouchRingBuffer_EnqueuesAndDequeuesInOrder()
    {
        var ring = new TouchRingBuffer(8);
        Assert.Equal(8, ring.Capacity);
        Assert.Equal(0, ring.Count);

        for (int i = 0; i < 8; i++)
        {
            var snap = new TouchSnapshot(1000 + i, i, 10f * i, 20f * i, TouchPhase.Moved);
            Assert.True(ring.TryEnqueue(snap));
        }

        Assert.Equal(8, ring.Count);
        // Buffer full
        Assert.False(ring.TryEnqueue(new TouchSnapshot(9999, 99, 0, 0, TouchPhase.Ended)));

        Span<TouchSnapshot> drained = stackalloc TouchSnapshot[16];
        int count = ring.Drain(drained);
        Assert.Equal(8, count);
        Assert.Equal(0, ring.Count);

        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(i, drained[i].PointerId);
            Assert.Equal(1000 + i, drained[i].Timestamp);
        }
    }

    [Fact]
    public void PointerCaptureTable_TracksAndReleasesPointers()
    {
        var table = new PointerCaptureTable();
        var view = new UI.Controls.Button();

        table.Capture(0, view);
        Assert.Same(view, table.GetCaptured(0));
        Assert.Null(table.GetCaptured(1));

        table.Release(0);
        Assert.Null(table.GetCaptured(0));
    }

    [Fact]
    public void HeadlessSwapchain_AcquiresAndPresentsFrames()
    {
        using var swapchain = new Rendering.HeadlessSwapchain(100, 200, 2.0f);
        Assert.Equal(100, swapchain.Width);
        Assert.Equal(200, swapchain.Height);
        Assert.Equal(2.0f, swapchain.DensityScale);

        using (var frame1 = swapchain.AcquireNextFrame())
        {
            Assert.NotNull(frame1.Canvas);
            Assert.Equal(1, frame1.FrameIndex);
            swapchain.Present(frame1);
        }

        using (var frame2 = swapchain.AcquireNextFrame())
        {
            Assert.NotNull(frame2.Canvas);
            Assert.Equal(2, frame2.FrameIndex);
            swapchain.Present(frame2);
        }

        swapchain.Resize(300, 400, 3.0f);
        Assert.Equal(300, swapchain.Width);
        Assert.Equal(400, swapchain.Height);
    }
}
