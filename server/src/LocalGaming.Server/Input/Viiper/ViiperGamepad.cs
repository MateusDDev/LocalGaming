using LocalGaming.Core.Input;
using Viiper.Client;
using Viiper.Client.Devices.Xbox360;
using Viiper.Client.Types;

namespace LocalGaming.Server.Input.Viiper;

/// <summary>Creates virtual Xbox 360 controllers through VIIPER.</summary>
public sealed class ViiperGamepadFactory(ViiperServer server, ILogger<ViiperGamepad> logger) : IVirtualGamepadFactory
{
    public async Task<IVirtualGamepad> CreateAsync(CancellationToken cancellationToken)
    {
        // One bus per controller: removing it removes everything, and VIIPER cleans empty buses itself.
        var bus = await server.RunAsync((c, ct) => c.BusCreateAsync(null, ct), cancellationToken);
        try
        {
            var device = await server.RunAsync(
                (c, ct) => c.BusDeviceAddAsync(bus.BusID, new DeviceCreateRequest { Type = "xbox360" }, ct),
                cancellationToken);
            var stream = await server.RunAsync(
                (c, ct) => c.ConnectDeviceAsync(bus.BusID, device.DevID, ct), cancellationToken);

            logger.LogInformation("Virtual Xbox 360 controller plugged in (bus {Bus}, device {Device})", bus.BusID, device.DevID);
            return new ViiperGamepad(server, bus.BusID, device.DevID, stream, logger);
        }
        catch
        {
            await ViiperGamepad.TryAsync(() => server.RunAsync((c, ct) => c.BusRemoveAsync(bus.BusID, ct), CancellationToken.None));
            throw;
        }
    }
}

/// <summary>One virtual Xbox 360 controller. Maps the neutral <see cref="GamepadState"/> to Xbox 360 input.</summary>
public sealed class ViiperGamepad : IVirtualGamepad
{
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(3);

    private static readonly (GamepadButtons From, Button To)[] ButtonMap =
    [
        (GamepadButtons.South, Button.A),
        (GamepadButtons.East, Button.B),
        (GamepadButtons.West, Button.X),
        (GamepadButtons.North, Button.Y),
        (GamepadButtons.LeftBumper, Button.LShoulder),
        (GamepadButtons.RightBumper, Button.RShoulder),
        (GamepadButtons.Select, Button.Back),
        (GamepadButtons.Start, Button.Start),
        (GamepadButtons.LeftStick, Button.LThumb),
        (GamepadButtons.RightStick, Button.RThumb),
        (GamepadButtons.DPadUp, Button.DPadUp),
        (GamepadButtons.DPadDown, Button.DPadDown),
        (GamepadButtons.DPadLeft, Button.DPadLeft),
        (GamepadButtons.DPadRight, Button.DPadRight),
        (GamepadButtons.Home, Button.Guide),
    ];

    private readonly ViiperServer _server;
    private readonly uint _busId;
    private readonly string _deviceId;
    private readonly ViiperDevice _device;
    private readonly ILogger _logger;
    private int _disposed;

    internal ViiperGamepad(ViiperServer server, uint busId, string deviceId, ViiperDevice device, ILogger logger)
    {
        _server = server;
        _busId = busId;
        _deviceId = deviceId;
        _device = device;
        _logger = logger;
    }

    public async ValueTask UpdateAsync(GamepadState state, CancellationToken cancellationToken) =>
        await _device.SendAsync(ToXbox360(state), cancellationToken);

    internal static Xbox360Input ToXbox360(GamepadState state)
    {
        uint buttons = 0;
        foreach (var (from, to) in ButtonMap)
        {
            if (state.Buttons.HasFlag(from))
            {
                buttons |= (uint)to;
            }
        }

        return new Xbox360Input
        {
            Buttons = buttons,
            Lt = Trigger(state.LeftTrigger),
            Rt = Trigger(state.RightTrigger),
            Lx = Axis(state.LeftX),
            Ly = Axis(-state.LeftY), // browser: down is positive; XInput: up is positive
            Rx = Axis(state.RightX),
            Ry = Axis(-state.RightY),
        };
    }

    private static byte Trigger(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * byte.MaxValue);

    private static short Axis(float value) => (short)Math.Clamp(Math.Round(value * short.MaxValue), short.MinValue, short.MaxValue);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await TryAsync(() => _server.RunAsync((c, ct) => c.BusDeviceRemoveAsync(_busId, _deviceId, ct), CancellationToken.None));

        // Closing the device stream can hang in VIIPER 0.9.0: never wait on it for long.
        var close = _device.DisposeAsync().AsTask();
        await Task.WhenAny(close, Task.Delay(CleanupTimeout));

        await TryAsync(() => _server.RunAsync((c, ct) => c.BusRemoveAsync(_busId, ct), CancellationToken.None));
        _logger.LogInformation("Virtual controller unplugged (bus {Bus})", _busId);
    }

    /// <summary>Best-effort cleanup step with a timeout; VIIPER also removes idle devices and empty buses on its own.</summary>
    internal static async Task TryAsync<T>(Func<Task<T>> step)
    {
        try
        {
            await step().WaitAsync(CleanupTimeout);
        }
        catch
        {
            // Ignored on purpose: see summary.
        }
    }
}
