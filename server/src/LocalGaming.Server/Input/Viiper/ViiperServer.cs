using System.Diagnostics;
using LocalGaming.Server.Hosting;
using Microsoft.Extensions.Options;
using Viiper.Client;

namespace LocalGaming.Server.Input.Viiper;

/// <summary>
/// Owns the connection to VIIPER. Starts <c>viiper server</c> on first use (bound to 127.0.0.1)
/// unless one is already running, and stops it with this server.
/// </summary>
public sealed class ViiperServer(IOptions<ViiperOptions> options, ILogger<ViiperServer> logger) : IAsyncDisposable
{
    private const string Host = "127.0.0.1";
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _connectGate = new(1, 1);

    // The API client is shared; calls on it are serialized to be safe.
    private readonly SemaphoreSlim _apiGate = new(1, 1);
    private ViiperClient? _client;
    private Process? _process;

    /// <summary>Runs one API command (create bus, add device…) on the shared client.</summary>
    public async Task<T> RunAsync<T>(Func<ViiperClient, CancellationToken, Task<T>> command, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(cancellationToken);
        await _apiGate.WaitAsync(cancellationToken);
        try
        {
            return await command(client, cancellationToken);
        }
        finally
        {
            _apiGate.Release();
        }
    }

    private async Task<ViiperClient> GetClientAsync(CancellationToken cancellationToken)
    {
        await _connectGate.WaitAsync(cancellationToken);
        try
        {
            if (_client is not null && await IsAliveAsync(_client))
            {
                return _client;
            }

            _client?.Dispose();
            _client = new ViiperClient(Host, options.Value.ApiPort, "");
            if (await IsAliveAsync(_client))
            {
                // Not started by us: we cannot know which interfaces it listens on (its default is all of them).
                logger.LogWarning(
                    "Using a VIIPER server that was already running on port {Port}. If it was started outside " +
                    "LocalGaming (e.g. VIIPER's autostart), it may be listening on the whole network: turn its autostart off",
                    options.Value.ApiPort);
                return _client;
            }

            StartProcess();
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < StartTimeout)
            {
                await Task.Delay(200, cancellationToken);
                if (await IsAliveAsync(_client))
                {
                    return _client;
                }
            }

            throw new InvalidOperationException("VIIPER did not start. Is it installed? See README, step 4.");
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private void StartProcess()
    {
        var settings = options.Value;
        var path = settings.ResolveExecutablePath();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("viiper.exe not found. Install VIIPER (README, step 4).", path);
        }

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true, // without a console, viiper would open its interactive UI
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
                 {
                     "server",
                     $"--usb.addr={Host}:{settings.UsbPort}",
                     $"--api.addr={Host}:{settings.ApiPort}",
                     "--api.auto-attach-local-client",
                     "--no-tray",
                     "--update-notify=none",
                 })
        {
            startInfo.ArgumentList.Add(arg);
        }

        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start VIIPER.");
        ChildProcessJob.Attach(_process);
        _ = DrainAsync(_process.StandardOutput);
        _ = DrainAsync(_process.StandardError);
        logger.LogInformation("Started VIIPER (pid {Pid}) on {Host}", _process.Id, Host);
    }

    private async Task DrainAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.Contains("ERROR", StringComparison.Ordinal) || line.Contains("WARN", StringComparison.Ordinal))
            {
                logger.LogWarning("viiper: {Line}", line);
            }
        }
    }

    private static async Task<bool> IsAliveAsync(ViiperClient client)
    {
        using var timeout = new CancellationTokenSource(PingTimeout);
        try
        {
            await client.PingAsync(timeout.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
        }

        _process?.Dispose();
        return ValueTask.CompletedTask;
    }
}
