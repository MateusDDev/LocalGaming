namespace LocalGaming.Core.Input;

/// <summary>
/// Buttons in the W3C "standard gamepad" layout: bit <c>i</c> is <c>gamepad.buttons[i]</c> in the browser.
/// Names are by position, so they fit Xbox, PlayStation and Switch-style pads alike.
/// </summary>
[Flags]
public enum GamepadButtons : uint
{
    None = 0,
    South = 1u << 0,          // Xbox A, PlayStation Cross
    East = 1u << 1,           // Xbox B, PlayStation Circle
    West = 1u << 2,           // Xbox X, PlayStation Square
    North = 1u << 3,          // Xbox Y, PlayStation Triangle
    LeftBumper = 1u << 4,
    RightBumper = 1u << 5,
    LeftTrigger = 1u << 6,    // digital view of the trigger; the analog value is separate
    RightTrigger = 1u << 7,
    Select = 1u << 8,         // Xbox View/Back, PlayStation Share
    Start = 1u << 9,          // Xbox Menu, PlayStation Options
    LeftStick = 1u << 10,     // stick click
    RightStick = 1u << 11,
    DPadUp = 1u << 12,
    DPadDown = 1u << 13,
    DPadLeft = 1u << 14,
    DPadRight = 1u << 15,
    Home = 1u << 16,          // Xbox Guide, PlayStation PS
}

/// <summary>
/// A snapshot of one controller, independent of how it is injected into Windows.
/// Triggers go from 0 (released) to 1. Sticks go from -1 to 1 with the browser's convention:
/// X positive is right, Y positive is <b>down</b>.
/// </summary>
public sealed record GamepadState(
    GamepadButtons Buttons,
    float LeftTrigger,
    float RightTrigger,
    float LeftX,
    float LeftY,
    float RightX,
    float RightY)
{
    /// <summary>Nothing pressed, sticks centered: what a controller goes back to when its client goes quiet.</summary>
    public static readonly GamepadState Neutral = new(GamepadButtons.None, 0, 0, 0, 0, 0, 0);
}
