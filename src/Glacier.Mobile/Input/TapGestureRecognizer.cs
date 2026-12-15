namespace Glacier.Mobile.Input;

using System;
using System.Diagnostics;

/// <summary>
/// Discrete tap and multi-tap (double/triple tap) gesture recognizer.
/// </summary>
public sealed class TapGestureRecognizer : IGestureRecognizer
{
    private const float MaxTapMovementSq = 100f; // 10dp tolerance
    private const float MaxMultiTapDistanceSq = 400f; // 20dp between consecutive taps
    private const double MaxPressDurationSeconds = 0.5;
    private const double MultiTapWindowSeconds = 0.35;

    private TouchSnapshot _startTouch;
    private TouchSnapshot _lastCompletedTap;
    private bool _tracking;
    private int _trackedPointerId = -1;
    private int _completedTapCount;

    public int NumberOfTapsRequired { get; set; } = 1;
    public GestureState State { get; private set; } = GestureState.Possible;
    public event Action? Tapped;

    public void ProcessTouch(in TouchEvent touch)
    {
        int required = Math.Max(1, NumberOfTapsRequired);

        switch (touch.Phase)
        {
            case TouchPhase.Began:
                if (!_tracking)
                {
                    if (_completedTapCount > 0)
                    {
                        double sinceLast = (touch.Timestamp - _lastCompletedTap.Timestamp) / (double)Stopwatch.Frequency;
                        float dxPrev = touch.X - _lastCompletedTap.X;
                        float dyPrev = touch.Y - _lastCompletedTap.Y;
                        if (sinceLast > MultiTapWindowSeconds || (dxPrev * dxPrev + dyPrev * dyPrev) > MaxMultiTapDistanceSq)
                        {
                            _completedTapCount = 0;
                        }
                    }

                    _trackedPointerId = touch.PointerId;
                    _startTouch = new TouchSnapshot(in touch);
                    _tracking = true;
                    State = GestureState.Possible;
                }
                break;

            case TouchPhase.Moved:
                if (_tracking && touch.PointerId == _trackedPointerId)
                {
                    float dx = touch.X - _startTouch.X;
                    float dy = touch.Y - _startTouch.Y;
                    if (dx * dx + dy * dy > MaxTapMovementSq)
                    {
                        _tracking = false;
                        _trackedPointerId = -1;
                        _completedTapCount = 0;
                        State = GestureState.Failed;
                    }
                }
                break;

            case TouchPhase.Ended:
                if (_tracking && touch.PointerId == _trackedPointerId)
                {
                    double tapDuration = (touch.Timestamp - _startTouch.Timestamp) / (double)Stopwatch.Frequency;
                    if (tapDuration < MaxPressDurationSeconds)
                    {
                        _completedTapCount++;
                        _lastCompletedTap = new TouchSnapshot(in touch);

                        if (_completedTapCount >= required)
                        {
                            _completedTapCount = 0;
                            State = GestureState.Ended;
                            Tapped?.Invoke();
                        }
                        else
                        {
                            State = GestureState.Possible;
                        }
                    }
                    else
                    {
                        _completedTapCount = 0;
                        State = GestureState.Failed;
                    }
                    _tracking = false;
                    _trackedPointerId = -1;
                }
                break;

            case TouchPhase.Cancelled:
                if (_tracking && touch.PointerId == _trackedPointerId)
                {
                    Reset();
                }
                break;
        }
    }

    public void Reset()
    {
        _tracking = false;
        _trackedPointerId = -1;
        _completedTapCount = 0;
        State = GestureState.Possible;
    }
}
