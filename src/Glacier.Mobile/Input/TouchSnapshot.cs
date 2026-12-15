namespace Glacier.Mobile.Input;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Value snapshot struct of <see cref="TouchEvent"/> suitable for SPSC ring buffers, temporal resampling, and gestures.
/// Naturally aligned to 32 bytes (8-byte boundary) for zero-penalty SIMD and lock-free ring transfer.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct TouchSnapshot : IEquatable<TouchSnapshot>
{
    public readonly long Timestamp;         // 8 bytes (offset 0)
    public readonly float X;                // 4 bytes (offset 8)
    public readonly float Y;                // 4 bytes (offset 12)
    public readonly int PointerId;          // 4 bytes (offset 16)
    public readonly float Pressure;         // 4 bytes (offset 20)
    public readonly TouchPhase Phase;       // 1 byte  (offset 24)
    public readonly TouchToolType ToolType; // 1 byte  (offset 25)
    public readonly byte Flags;             // 1 byte  (offset 26)
    private readonly byte _pad0;            // 1 byte  (offset 27)
    private readonly uint _pad1;            // 4 bytes (offset 28) - Total 32 bytes

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TouchSnapshot(long timestamp, int id, float x, float y, TouchPhase phase)
        : this(timestamp, id, x, y, phase, 1.0f, TouchToolType.Finger, 0)
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TouchSnapshot(
        long timestamp,
        int id,
        float x,
        float y,
        TouchPhase phase,
        float pressure,
        TouchToolType toolType = TouchToolType.Finger,
        byte flags = 0)
    {
        Timestamp = timestamp;
        X = x;
        Y = y;
        PointerId = id;
        Pressure = pressure;
        Phase = phase;
        ToolType = toolType;
        Flags = flags;
        _pad0 = 0;
        _pad1 = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TouchSnapshot(in TouchEvent e)
    {
        Timestamp = e.Timestamp;
        X = e.X;
        Y = e.Y;
        PointerId = e.PointerId;
        Pressure = e.Pressure;
        Phase = e.Phase;
        ToolType = e.ToolType;
        Flags = e.Flags;
        _pad0 = 0;
        _pad1 = 0;
    }

    public bool Equals(TouchSnapshot other) =>
        Timestamp == other.Timestamp &&
        X.Equals(other.X) &&
        Y.Equals(other.Y) &&
        PointerId == other.PointerId &&
        Pressure.Equals(other.Pressure) &&
        Phase == other.Phase &&
        ToolType == other.ToolType &&
        Flags == other.Flags;

    public override bool Equals(object? obj) => obj is TouchSnapshot other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Timestamp, X, Y, PointerId, Pressure, (byte)Phase, (byte)ToolType, Flags);
    public static bool operator ==(TouchSnapshot left, TouchSnapshot right) => left.Equals(right);
    public static bool operator !=(TouchSnapshot left, TouchSnapshot right) => !left.Equals(right);
}
