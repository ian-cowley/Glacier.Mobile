namespace Glacier.Mobile.Input;

using System;
using System.Runtime.CompilerServices;

/// <summary>
/// Zero-allocation VSync touch resampler that aligns 240Hz/480Hz digitizer samples
/// to discrete 60/120Hz display frame timestamps using linear interpolation.
/// </summary>
public static class TouchResampler
{
    /// <summary>
    /// Resamples an ordered span of <see cref="TouchSnapshot"/> contacts for a single pointer
    /// at <paramref name="targetTimestamp"/>. Falls back to the closest sample if bracketing samples are absent.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryResampleAtTimestamp(
        ReadOnlySpan<TouchSnapshot> samples,
        int pointerId,
        long targetTimestamp,
        out TouchSnapshot resampled)
    {
        int prevIdx = -1;
        int nextIdx = -1;
        int lastForPointer = -1;

        for (int i = 0; i < samples.Length; i++)
        {
            if (samples[i].PointerId != pointerId) continue;
            lastForPointer = i;

            long ts = samples[i].Timestamp;
            if (ts <= targetTimestamp)
            {
                prevIdx = i;
            }
            else if (nextIdx < 0)
            {
                nextIdx = i;
                break;
            }
        }

        if (lastForPointer < 0)
        {
            resampled = default;
            return false;
        }

        if (prevIdx >= 0 && nextIdx >= 0)
        {
            ref readonly var a = ref samples[prevIdx];
            ref readonly var b = ref samples[nextIdx];
            long span = b.Timestamp - a.Timestamp;
            if (span <= 0)
            {
                resampled = a;
                return true;
            }

            float t = Math.Clamp((float)((targetTimestamp - a.Timestamp) / (double)span), 0f, 1f);
            resampled = new TouchSnapshot(
                targetTimestamp,
                pointerId,
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t,
                b.Phase == TouchPhase.Ended || b.Phase == TouchPhase.Cancelled ? b.Phase : TouchPhase.Moved,
                a.Pressure + (b.Pressure - a.Pressure) * t,
                a.ToolType,
                a.Flags);
            return true;
        }

        resampled = prevIdx >= 0 ? samples[prevIdx] : samples[lastForPointer];
        return true;
    }
}
