namespace Glacier.Mobile.Input;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

/// <summary>
/// Hardware-accelerated gesture physics, spring solver, and overscroll kernels.
/// Uses <see cref="Vector512{T}"/> / <see cref="Vector256{T}"/> / <see cref="Vector128{T}"/>
/// and ARM64 <see cref="AdvSimd"/> FMA with scalar fast-paths for N=1 and N=2.
/// </summary>
public static unsafe class GestureKernels
{
    // Threshold to prevent asymptotic subnormal float penalties (< 1.175494e-38)
    public const float VelocityEpsilon = 0.001f;

    /// <summary>
    /// Applies exponential inertial decay across a batch of velocity vectors.
    /// Clamps asymptotic decay to zero when falling below <see cref="VelocityEpsilon"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void ApplyInertiaDamping(
        Span<float> velocities,
        float frictionCoefficient)
    {
        int count = velocities.Length;
        if (count == 0) return;

        ref float vRef = ref velocities[0];

        if (count == 1)
        {
            float v = vRef * frictionCoefficient;
            vRef = MathF.Abs(v) < VelocityEpsilon ? 0.0f : v;
            return;
        }

        if (count == 2)
        {
            float v0 = vRef * frictionCoefficient;
            float v1 = Unsafe.Add(ref vRef, 1) * frictionCoefficient;
            vRef = MathF.Abs(v0) < VelocityEpsilon ? 0.0f : v0;
            Unsafe.Add(ref vRef, 1) = MathF.Abs(v1) < VelocityEpsilon ? 0.0f : v1;
            return;
        }

        if (count == 4 && Vector128.IsHardwareAccelerated)
        {
            var vFriction = Vector128.Create(frictionCoefficient);
            var vEps = Vector128.Create(VelocityEpsilon);
            var vZero = Vector128<float>.Zero;

            var v = Vector128.LoadUnsafe(ref vRef);
            var damped = v * vFriction;
            var vAbs = Vector128.Abs(damped);
            var vMask = Vector128.GreaterThanOrEqual(vAbs, vEps);
            damped = Vector128.ConditionalSelect(vMask, damped, vZero);
            damped.StoreUnsafe(ref vRef);
            return;
        }

        fixed (float* pVel = velocities)
        {
            int i = 0;

            if (Vector512.IsHardwareAccelerated && count >= 16)
            {
                var vFriction = Vector512.Create(frictionCoefficient);
                var vEps = Vector512.Create(VelocityEpsilon);
                var vZero = Vector512<float>.Zero;

                for (; i <= count - 16; i += 16)
                {
                    var v = Vector512.Load(pVel + i);
                    var damped = v * vFriction;
                    var vAbs = Vector512.Abs(damped);
                    var vMask = Vector512.GreaterThanOrEqual(vAbs, vEps);
                    damped = Vector512.ConditionalSelect(vMask, damped, vZero);
                    Vector512.Store(damped, pVel + i);
                }
            }

            if (Vector256.IsHardwareAccelerated && i <= count - 8)
            {
                var vFriction = Vector256.Create(frictionCoefficient);
                var vEps = Vector256.Create(VelocityEpsilon);
                var vZero = Vector256<float>.Zero;

                for (; i <= count - 8; i += 8)
                {
                    var v = Vector256.Load(pVel + i);
                    var damped = v * vFriction;
                    var vAbs = Vector256.Abs(damped);
                    var vMask = Vector256.GreaterThanOrEqual(vAbs, vEps);
                    damped = Vector256.ConditionalSelect(vMask, damped, vZero);
                    Vector256.Store(damped, pVel + i);
                }
            }

            if (Vector128.IsHardwareAccelerated && i <= count - 4)
            {
                var vFriction = Vector128.Create(frictionCoefficient);
                var vEps = Vector128.Create(VelocityEpsilon);
                var vZero = Vector128<float>.Zero;

                for (; i <= count - 4; i += 4)
                {
                    var v = Vector128.Load(pVel + i);
                    var damped = v * vFriction;
                    var vAbs = Vector128.Abs(damped);
                    var vMask = Vector128.GreaterThanOrEqual(vAbs, vEps);
                    damped = Vector128.ConditionalSelect(vMask, damped, vZero);
                    Vector128.Store(damped, pVel + i);
                }
            }

            for (; i < count; i++)
            {
                float v = pVel[i] * frictionCoefficient;
                pVel[i] = MathF.Abs(v) < VelocityEpsilon ? 0.0f : v;
            }
        }
    }

    /// <summary>
    /// Advances a batch of interruptible damped spring oscillators (semi-implicit Euler with sub-stepping)
    /// across SoA <paramref name="positions"/>, <paramref name="velocities"/>, and <paramref name="targets"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void StepSpringBatch(
        Span<float> positions,
        Span<float> velocities,
        ReadOnlySpan<float> targets,
        float stiffness,
        float dampingRatio,
        float dt)
    {
        int count = positions.Length;
        if (count == 0 || dt <= 0f) return;
        if (velocities.Length < count || targets.Length < count)
            throw new ArgumentException("Spring state spans must have length >= positions.Length.");

        float dampingCoeff = 2.0f * dampingRatio * MathF.Sqrt(MathF.Max(0f, stiffness));
        int substeps = dt > 1f / 240f ? Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 8) : 1;
        float subDt = dt / substeps;

        fixed (float* pPos = positions)
        fixed (float* pVel = velocities)
        fixed (float* pTgt = targets)
        {
            for (int step = 0; step < substeps; step++)
            {
                int i = 0;

                if (Vector512.IsHardwareAccelerated && count >= 16)
                {
                    var vK = Vector512.Create(stiffness);
                    var vC = Vector512.Create(dampingCoeff);
                    var vDt = Vector512.Create(subDt);

                    for (; i <= count - 16; i += 16)
                    {
                        var x = Vector512.Load(pPos + i);
                        var v = Vector512.Load(pVel + i);
                        var t = Vector512.Load(pTgt + i);
                        var accel = (t - x) * vK - v * vC;
                        v += accel * vDt;
                        x += v * vDt;
                        Vector512.Store(v, pVel + i);
                        Vector512.Store(x, pPos + i);
                    }
                }

                if (Vector256.IsHardwareAccelerated && i <= count - 8)
                {
                    var vK = Vector256.Create(stiffness);
                    var vC = Vector256.Create(dampingCoeff);
                    var vDt = Vector256.Create(subDt);

                    for (; i <= count - 8; i += 8)
                    {
                        var x = Vector256.Load(pPos + i);
                        var v = Vector256.Load(pVel + i);
                        var t = Vector256.Load(pTgt + i);
                        var accel = (t - x) * vK - v * vC;
                        v += accel * vDt;
                        x += v * vDt;
                        Vector256.Store(v, pVel + i);
                        Vector256.Store(x, pPos + i);
                    }
                }

                if (AdvSimd.IsSupported && i <= count - 4)
                {
                    var vK = Vector128.Create(stiffness);
                    var vC = Vector128.Create(dampingCoeff);
                    var vDt = Vector128.Create(subDt);

                    for (; i <= count - 4; i += 4)
                    {
                        var x = AdvSimd.LoadVector128(pPos + i);
                        var v = AdvSimd.LoadVector128(pVel + i);
                        var t = AdvSimd.LoadVector128(pTgt + i);
                        var force = AdvSimd.Multiply(AdvSimd.Subtract(t, x), vK);
                        var accel = AdvSimd.FusedMultiplySubtract(force, v, vC);
                        v = AdvSimd.FusedMultiplyAdd(v, accel, vDt);
                        x = AdvSimd.FusedMultiplyAdd(x, v, vDt);
                        AdvSimd.Store(pVel + i, v);
                        AdvSimd.Store(pPos + i, x);
                    }
                }
                else if (Vector128.IsHardwareAccelerated && i <= count - 4)
                {
                    var vK = Vector128.Create(stiffness);
                    var vC = Vector128.Create(dampingCoeff);
                    var vDt = Vector128.Create(subDt);

                    for (; i <= count - 4; i += 4)
                    {
                        var x = Vector128.Load(pPos + i);
                        var v = Vector128.Load(pVel + i);
                        var t = Vector128.Load(pTgt + i);
                        var accel = (t - x) * vK - v * vC;
                        v += accel * vDt;
                        x += v * vDt;
                        Vector128.Store(v, pVel + i);
                        Vector128.Store(x, pPos + i);
                    }
                }

                for (; i < count; i++)
                {
                    float x = pPos[i];
                    float v = pVel[i];
                    float accel = (pTgt[i] - x) * stiffness - v * dampingCoeff;
                    v += accel * subDt;
                    x += v * subDt;
                    pVel[i] = v;
                    pPos[i] = x;
                }
            }
        }
    }

    /// <summary>
    /// Computes iOS-style asymptotic rubber-band overscroll displacement:
    /// <c>sign(offset) * (1 - 1 / (|offset| * c / dimension + 1)) * dimension</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeRubberBandOffset(float overscrollDelta, float viewportDimension, float coefficient = 0.55f)
    {
        if (viewportDimension <= 0f || overscrollDelta == 0f) return 0f;
        float abs = MathF.Abs(overscrollDelta);
        float damped = (1.0f - (1.0f / ((abs * coefficient / viewportDimension) + 1.0f))) * viewportDimension;
        return overscrollDelta >= 0f ? damped : -damped;
    }

    /// <summary>
    /// Computes instantaneous velocity in points per second from delta position and delta time.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeVelocity(float deltaPos, float dt)
    {
        if (dt <= 0.00001f) return 0f;
        return deltaPos / dt;
    }
}
