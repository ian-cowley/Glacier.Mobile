namespace Glacier.Mobile.Input;

/// <summary>
/// Lifecycle phase of an active touch pointer contact.
/// </summary>
public enum TouchPhase : byte
{
    Began,
    Moved,
    Stationary,
    Ended,
    Cancelled
}

/// <summary>
/// Input device tool classification for pointer contacts.
/// </summary>
public enum TouchToolType : byte
{
    Finger = 0,
    Stylus = 1,
    Mouse = 2
}
