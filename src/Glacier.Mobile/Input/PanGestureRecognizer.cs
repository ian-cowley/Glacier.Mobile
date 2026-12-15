namespace Glacier.Mobile.Input;

using System;
using System.Diagnostics;

/// <summary>
/// Continuous panning / dragging gesture recognizer with configurable 8dp touch slop,
/// velocity tracking, and incremental delta emission.
/// </summary>
public sealed class PanGestureRecognizer : IGestureRecognizer
{
    public const float DefaultTouchSlopDp = 8.0f;

    private TouchSnapshot _startTouch;
    private TouchSnapshot _lastTouch;
    private bool _hasActivePointer;
    private bool _slopExceeded;
    private int _trackedPointerId = -1;

    public float TouchSlop { get; set; } = DefaultTouchSlopDp;
    public float TranslationX { get; private set; }
    public float TranslationY { get; private set; }
    public float DeltaX { get; private set; }
    public float DeltaY { get; private set; }
    public float VelocityX { get; private set; }
    public float VelocityY { get; private set; }
    public GestureState State { get; private set; } = GestureState.Possible;

    public event Action<PanGestureRecognizer>? StateChanged;

    public void ProcessTouch(in TouchEvent touch)
    {
        switch (touch.Phase)
        {
            case TouchPhase.Began:
                if (!_hasActivePointer)
                {
                    _trackedPointerId = touch.PointerId;
                    _hasActivePointer = true;
                    _startTouch = new TouchSnapshot(in touch);
                    _lastTouch = _startTouch;
                    TranslationX = 0f;
                    TranslationY = 0f;
                    DeltaX = 0f;
                    DeltaY = 0f;
                    VelocityX = 0f;
                    VelocityY = 0f;

                    if (TouchSlop <= 0f)
                    {
                        _slopExceeded = true;
                        State = GestureState.Began;
                        StateChanged?.Invoke(this);
                    }
                    else
                    {
                        _slopExceeded = false;
                        State = GestureState.Possible;
                    }
                }
                break;

            case TouchPhase.Moved:
                if (_hasActivePointer && touch.PointerId == _trackedPointerId)
                {
                    float totalDx = touch.X - _startTouch.X;
                    float totalDy = touch.Y - _startTouch.Y;

                    if (!_slopExceeded)
                    {
                        if (totalDx * totalDx + totalDy * totalDy < TouchSlop * TouchSlop)
                            return;

                        _slopExceeded = true;
                        DeltaX = touch.X - _lastTouch.X;
                        DeltaY = touch.Y - _lastTouch.Y;
                        TranslationX = totalDx;
                        TranslationY = totalDy;
                        UpdateVelocity(in touch);
                        _lastTouch = new TouchSnapshot(in touch);
                        State = GestureState.Began;
                        StateChanged?.Invoke(this);
                        return;
                    }

                    DeltaX = touch.X - _lastTouch.X;
                    DeltaY = touch.Y - _lastTouch.Y;
                    TranslationX = totalDx;
                    TranslationY = totalDy;
                    UpdateVelocity(in touch);

                    _lastTouch = new TouchSnapshot(in touch);
                    State = GestureState.Changed;
                    StateChanged?.Invoke(this);
                }
                break;

            case TouchPhase.Ended:
                if (_hasActivePointer && touch.PointerId == _trackedPointerId)
                {
                    DeltaX = touch.X - _lastTouch.X;
                    DeltaY = touch.Y - _lastTouch.Y;
                    TranslationX = touch.X - _startTouch.X;
                    TranslationY = touch.Y - _startTouch.Y;
                    _hasActivePointer = false;
                    _trackedPointerId = -1;

                    if (_slopExceeded)
                    {
                        State = GestureState.Ended;
                        StateChanged?.Invoke(this);
                    }
                    else
                    {
                        State = GestureState.Failed;
                    }
                }
                break;

            case TouchPhase.Cancelled:
                if (_hasActivePointer && touch.PointerId == _trackedPointerId)
                {
                    bool wasActive = _slopExceeded;
                    DeltaX = 0f;
                    DeltaY = 0f;
                    _hasActivePointer = false;
                    _slopExceeded = false;
                    _trackedPointerId = -1;
                    State = GestureState.Cancelled;
                    if (wasActive)
                    {
                        StateChanged?.Invoke(this);
                    }
                }
                break;
        }
    }

    private void UpdateVelocity(in TouchEvent touch)
    {
        double dtSeconds = (touch.Timestamp - _lastTouch.Timestamp) / (double)Stopwatch.Frequency;
        if (dtSeconds > 0.0001)
        {
            VelocityX = (float)(DeltaX / dtSeconds);
            VelocityY = (float)(DeltaY / dtSeconds);
        }
    }

    public void Reset()
    {
        _hasActivePointer = false;
        _slopExceeded = false;
        _trackedPointerId = -1;
        DeltaX = 0f;
        DeltaY = 0f;
        VelocityX = 0f;
        VelocityY = 0f;
        State = GestureState.Possible;
    }
}
