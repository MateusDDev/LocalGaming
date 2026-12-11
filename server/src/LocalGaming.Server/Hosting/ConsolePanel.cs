using System.Net;
using System.Text;
using LocalGaming.Server.Streaming.WebRtc;
using Microsoft.Extensions.Options;
using QRCoder;

namespace LocalGaming.Server.Hosting;

/// <summary>
/// The server's face when it runs in a terminal: where to open it (with a QR code for the phone)
/// and a few keys. Logs keep flowing below; the panel is printed again on demand.
/// Does nothing when there is no interactive console (e.g. output redirected to a file).
/// </summary>
public sealed class ConsolePanel(
    IOptions<HostingOptions> hosting,
    AccessKey accessKey,
    WebRtcSessionManager sessions,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return;
        }

        Console.OutputEncoding = Encoding.UTF8;
        if (!await WaitForStartAsync(stoppingToken))
        {
            return;
        }

        PrintPanel();

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!Console.KeyAvailable)
            {
                await Task.Delay(100, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
                continue;
            }

            switch (char.ToUpperInvariant(Console.ReadKey(intercept: true).KeyChar))
            {
                case 'Q':
                    Write(ConsoleColor.Yellow, "\n  Encerrando o LocalGaming…\n");
                    lifetime.StopApplication();
                    return;
                case 'U':
                    PrintPanel();
                    break;
                case 'S':
                    var (clients, controllers) = sessions.Snapshot();
                    Write(ConsoleColor.Cyan, $"\n  {clients} cliente(s) conectado(s) · {controllers} controle(s) em uso\n\n");
                    break;
            }
        }
    }

    private async Task<bool> WaitForStartAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource();
        using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await Task.WhenAny(started.Task, Task.Delay(Timeout.Infinite, stoppingToken)).ConfigureAwait(false);
        return started.Task.IsCompleted;
    }

    private void PrintPanel()
    {
        var settings = hosting.Value;
        var addresses = LocalCertificate.CurrentAddresses().Where(a => !IPAddress.IsLoopback(a)).ToArray();

        Console.WriteLine();
        Write(ConsoleColor.Magenta, "  ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━\n");
        Write(ConsoleColor.White, "   🎮  LocalGaming está no ar\n");
        Write(ConsoleColor.Magenta, "  ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━\n\n");

        if (addresses.Length == 0)
        {
            Write(ConsoleColor.Yellow, "   Nenhuma rede encontrada: só este PC consegue abrir.\n");
        }

        foreach (var address in addresses)
        {
            Write(ConsoleColor.Gray, "   Com controle   ");
            Write(ConsoleColor.Green, $"https://{address}:{settings.HttpsPort}\n");
            Write(ConsoleColor.Gray, "   Só vídeo/som   ");
            Write(ConsoleColor.DarkGray, $"http://{address}:{settings.HttpPort}\n");
        }

        Write(ConsoleColor.Gray, "   Neste PC       ");
        Write(ConsoleColor.DarkGray, $"http://localhost:{settings.HttpPort}\n");

        Write(ConsoleColor.Gray, "\n   Senha          ");
        Write(ConsoleColor.Yellow, $"{accessKey.Value}\n");
        Write(ConsoleColor.DarkGray, "                  nova a cada vez que o servidor sobe: ao fechar, ninguém mais entra com ela\n");

        if (addresses.Length > 0)
        {
            var link = accessKey.LinkFor($"https://{addresses[0]}:{settings.HttpsPort}");
            Write(ConsoleColor.Gray, "\n   Link com a senha (para mandar a quem vai jogar):\n   ");
            Write(ConsoleColor.Cyan, $"{link}\n");
            Write(ConsoleColor.Gray, "\n   Ou aponte a câmera do celular (na 1ª vez, aceite o aviso do certificado):\n\n");
            Console.WriteLine(QrCode(link));
        }

        Write(ConsoleColor.DarkGray, "   [Q] encerrar   [U] mostrar endereços   [S] clientes e controles   (Ctrl+C também encerra)\n");
        Write(ConsoleColor.Magenta, "  ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━\n\n");
    }

    /// <summary>Compact QR (two rows per text line), indented to match the panel.</summary>
    private static string QrCode(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.L);
        var art = new AsciiQRCode(data).GetGraphicSmall();
        return string.Join('\n', art.Split('\n').Select(line => "   " + line));
    }

    private static void Write(ConsoleColor color, string text)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = previous;
    }
}
