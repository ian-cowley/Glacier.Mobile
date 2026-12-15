namespace Glacier.Mobile.UI.Animation;

using System;
using System.Runtime.InteropServices;
using Glacier.Mobile.Input;

/// <summary>
/// Interruptible, velocity-preserving damped harmonic spring animation
/// powered by <see cref="GestureKernels.StepSpringBatch"/>.
/// </summary>
public sealed class SpringAnimation
{
    private float _value;
    private float _velocity;
    private float _target;

    public float Value => _value;
    public float Velocity => _velocity;
    public float Target => _target;
    public float Stiffness { get; set; } = 320f;
    public float DampingRatio { get; set; } = 0.85f;
    public float RestThreshold { get; set; } = 0.01f;
    public bool IsActive { get; private set; }

    public SpringAnimation(float initialValue = 0f)
    {
        _value = initialValue;
        _target = initialValue;
    }

    public void SetImmediate(float value)
    {
        _value = value;
        _target = value;
        _velocity = 0f;
        IsActive = false;
    }

    /// <summary>
    /// Redirects the spring toward a new <paramref name="target"/> while preserving current momentum.
    /// </summary>
    public void AnimateTo(float target, float? initialVelocity = null)
    {
        _target = target;
        if (initialVelocity.HasValue)
            _velocity = initialVelocity.Value;
        IsActive = MathF.Abs(_target - _value) > RestThreshold || MathF.Abs(_velocity) > RestThreshold;
    }

    public bool Step(float dt)
    {
        if (!IsActive || dt <= 0f) return false;

        float targetLocal = _target;
        GestureKernels.StepSpringBatch(
            MemoryMarshal.CreateSpan(ref _value, 1),
            MemoryMarshal.CreateSpan(ref _velocity, 1),
            MemoryMarshal.CreateReadOnlySpan(ref targetLocal, 1),
            Stiffness,
            DampingRatio,
            dt);

        if (MathF.Abs(_target - _value) <= RestThreshold && MathF.Abs(_velocity) <= RestThreshold)
        {
            _value = _target;
            _velocity = 0f;
            IsActive = false;
            return false;
        }

        return true;
    }
}
