using System.Text.Json;
using System.Text.Json.Serialization;
using LocalGaming.Core.Input;

namespace LocalGaming.Core.Protocol;

/// <summary>
/// Messages exchanged with clients over the control channel (a WebRTC DataChannel today).
/// Transport-independent: a native client sends exactly the same JSON.
/// The TypeScript mirror lives in client/src/protocol/messages.ts; keep both in sync.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PingMessage), "ping")]
[JsonDerivedType(typeof(PongMessage), "pong")]
[JsonDerivedType(typeof(GamepadMessage), "gamepad")]
[JsonDerivedType(typeof(GamepadDisconnectedMessage), "gamepadDisconnected")]
public abstract record ControlMessage;

/// <summary>Client → server. Echoed back as <see cref="PongMessage"/> to measure round-trip time.</summary>
public sealed record PingMessage(int Sequence, double ClientTime) : ControlMessage;

/// <summary>Server → client. Carries the ping's values back untouched.</summary>
public sealed record PongMessage(int Sequence, double ClientTime) : ControlMessage;

/// <summary>
/// Client → server. The full state of one controller on the client. Sent whenever something changes
/// and at least every ~100 ms; the server treats silence as "released" (see GamepadState.Neutral).
/// </summary>
/// <param name="Index">Which controller on that client (0-3); each one becomes its own virtual pad.</param>
/// <param name="Buttons">Bit i = standard gamepad button i (see <see cref="GamepadButtons"/>).</param>
/// <param name="LeftTrigger">0 to 1.</param>
/// <param name="RightTrigger">0 to 1.</param>
/// <param name="LeftX">-1 (left) to 1 (right).</param>
/// <param name="LeftY">-1 (up) to 1 (down), as the browser reports it.</param>
/// <param name="RightX">-1 (left) to 1 (right).</param>
/// <param name="RightY">-1 (up) to 1 (down).</param>
/// <param name="SentAt">
/// Client clock (ms) when the browser sent it. Only compared with the same client's previous messages,
/// to tell a network delay apart from a browser that stopped sending. Optional.
/// </param>
public sealed record GamepadMessage(
    int Index,
    uint Buttons,
    float LeftTrigger,
    float RightTrigger,
    float LeftX,
    float LeftY,
    float RightX,
    float RightY,
    double? SentAt = null) : ControlMessage
{
    public const int MaxControllersPerClient = 4;

    /// <summary>Converts to a <see cref="GamepadState"/>, clamping every value: clients are not trusted.</summary>
    public GamepadState ToState() => new(
        (GamepadButtons)Buttons & AllButtons,
        Clamp(LeftTrigger, 0, 1),
        Clamp(RightTrigger, 0, 1),
        Clamp(LeftX, -1, 1),
        Clamp(LeftY, -1, 1),
        Clamp(RightX, -1, 1),
        Clamp(RightY, -1, 1));

    private const GamepadButtons AllButtons = (GamepadButtons)((1u << 17) - 1);

    private static float Clamp(float value, float min, float max) => float.IsNaN(value) ? 0 : Math.Clamp(value, min, max);
}

/// <summary>Client → server. The client's controller <paramref name="Index"/> was unplugged.</summary>
public sealed record GamepadDisconnectedMessage(int Index) : ControlMessage;

// Out-of-order: the "type" field does not have to come first in the JSON a client sends.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, AllowOutOfOrderMetadataProperties = true)]
[JsonSerializable(typeof(ControlMessage))]
public sealed partial class ProtocolJsonContext : JsonSerializerContext;
