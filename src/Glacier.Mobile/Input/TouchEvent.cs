namespace Glacier.Mobile.Input;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Transient, zero-allocation stack-only touch event for high-frequency 120Hz/240Hz input dispatch.
/// Naturally aligned to 32 bytes (8-byte boundary) without Pack=1.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly ref struct TouchEvent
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
    public TouchEvent(int id, float x, float y, TouchPhase phase)
        : this(Stopwatch.GetTimestamp(), id, x, y, phase, 1.0f, TouchToolType.Finger, 0)
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TouchEvent(long timestamp, int id, float x, float y, TouchPhase phase)
        : this(timestamp, id, x, y, phase, 1.0f, TouchToolType.Finger, 0)
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TouchEvent(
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
}
