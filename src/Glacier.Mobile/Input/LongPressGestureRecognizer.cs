namespace Glacier.Mobile.Input;

using System;
using System.Diagnostics;

/// <summary>
/// Long-press gesture recognizer firing once hold duration meets <see cref="MinimumPressDurationSeconds"/>
/// without exceeding <see cref="AllowableMovement"/>.
/// </summary>
public sealed class LongPressGestureRecognizer : IGestureRecognizer
{
    private TouchSnapshot _startTouch;
    private bool _tracking;
    private bool _triggered;
    private int _trackedPointerId = -1;

    public double MinimumPressDurationSeconds { get; set; } = 0.5;
    public float AllowableMovement { get; set; } = 10f;
    public GestureState State { get; private set; } = GestureState.Possible;

    public event Action<LongPressGestureRecognizer>? LongPressed;

    public void ProcessTouch(in TouchEvent touch)
    {
        switch (touch.Phase)
        {
            case TouchPhase.Began:
                if (!_tracking)
                {
                    _trackedPointerId = touch.PointerId;
                    _startTouch = new TouchSnapshot(in touch);
                    _tracking = true;
                    _triggered = false;
                    State = GestureState.Possible;
                }
                break;

            case TouchPhase.Moved:
            case TouchPhase.Stationary:
                if (_tracking && touch.PointerId == _trackedPointerId)
                {
                    float dx = touch.X - _startTouch.X;
                    float dy = touch.Y - _startTouch.Y;
                    if (dx * dx + dy * dy > AllowableMovement * AllowableMovement)
                    {
                        _tracking = false;
                        _trackedPointerId = -1;
                        State = _triggered ? GestureState.Cancelled : GestureState.Failed;
                        return;
                    }

                    EvaluateElapsed(touch.Timestamp);
                }
                break;

            case TouchPhase.Ended:
                if (_tracking && touch.PointerId == _trackedPointerId)
                {
                    EvaluateElapsed(touch.Timestamp);
                    _tracking = false;
                    _trackedPointerId = -1;
                    State = _triggered ? GestureState.Ended : GestureState.Failed;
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

    /// <summary>
    /// Evaluates elapsed press duration against a frame timestamp even if the finger is stationary without move events.
    /// </summary>
    public void UpdateTimestamp(long currentTimestamp)
    {
        if (_tracking && !_triggered)
        {
            EvaluateElapsed(currentTimestamp);
        }
    }

    private void EvaluateElapsed(long timestamp)
    {
        if (_triggered) return;
        double elapsed = (timestamp - _startTouch.Timestamp) / (double)Stopwatch.Frequency;
        if (elapsed >= MinimumPressDurationSeconds)
        {
            _triggered = true;
            State = GestureState.Began;
            LongPressed?.Invoke(this);
        }
    }

    public void Reset()
    {
        _tracking = false;
        _triggered = false;
        _trackedPointerId = -1;
        State = GestureState.Possible;
    }
}
