using LocalGaming.Core.Audio;
using LocalGaming.Core.Input;
using LocalGaming.Core.Media;
using LocalGaming.Core.Video;
using LocalGaming.Server.Api;
using LocalGaming.Server.Capture.Audio;
using LocalGaming.Server.Capture.Ffmpeg;
using LocalGaming.Server.Hosting;
using LocalGaming.Server.Input.Viiper;
using LocalGaming.Server.Streaming;
using LocalGaming.Server.Streaming.WebRtc;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// The game competes for the CPU: above normal keeps capture, audio and input on time without
// slowing the game noticeably (this process uses little CPU itself).
try
{
    System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal;
}
catch (System.ComponentModel.Win32Exception)
{
}

// HTTP for video/audio anywhere; HTTPS (self-signed) because browsers only allow the Gamepad API on secure pages.
var hosting = builder.Configuration.GetSection(HostingOptions.SectionName).Get<HostingOptions>() ?? new HostingOptions();
using (var bootLogger = LoggerFactory.Create(l => l.AddConsole()))
{
    var certificate = LocalCertificate.GetOrCreate(hosting.ResolveCertificatePath(), bootLogger.CreateLogger("LocalGaming.Https"));
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.ListenAnyIP(hosting.HttpPort);
        kestrel.ListenAnyIP(hosting.HttpsPort, listen => listen.UseHttps(certificate));
    });
}

builder.Services.Configure<HostingOptions>(builder.Configuration.GetSection(HostingOptions.SectionName));
builder.Services.Configure<FfmpegOptions>(builder.Configuration.GetSection(FfmpegOptions.SectionName));
builder.Services.Configure<AudioCaptureOptions>(builder.Configuration.GetSection(AudioCaptureOptions.SectionName));

// Capture: swap these registrations to change how video/audio are captured and encoded.
builder.Services.AddSingleton<IEncodedVideoSource, FfmpegVideoSource>();
builder.Services.AddSingleton<IEncodedAudioSource, WasapiOpusAudioSource>();

// One broadcaster per media: shared by every viewer, started on demand.
builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILogger<StreamSources>>();
    var video = sp.GetRequiredService<IEncodedVideoSource>();
    var audio = sp.GetRequiredService<IEncodedAudioSource>();
    var audioEnabled = sp.GetRequiredService<IOptions<AudioCaptureOptions>>().Value.Enabled;

    return new StreamSources(
        new MediaBroadcaster<EncodedVideoFrame>(video.RunAsync, ex => logger.LogError(ex, "Video source failed")),
        audioEnabled
            ? new MediaBroadcaster<EncodedAudioFrame>(audio.RunAsync, ex => logger.LogError(ex, "Audio source failed"))
            : null,
        audio.SampleRate,
        audio.Channels);
});

// Input: each client's controllers become virtual Xbox 360 controllers through VIIPER.
if (builder.Configuration.GetValue("Input:Enabled", true))
{
    builder.Services.Configure<ViiperOptions>(builder.Configuration.GetSection(ViiperOptions.SectionName));
    builder.Services.AddSingleton<ViiperServer>();
    builder.Services.AddSingleton<IVirtualGamepadFactory, ViiperGamepadFactory>();
}

// Transport: WebRTC today; another transport would reuse the same StreamSources.
builder.Services.AddSingleton<WebRtcSessionManager>();

// New random password on every start: closing the server revokes every key handed out before.
builder.Services.AddSingleton<AccessKey>();

// Terminal panel: addresses, QR code and keys (only when running in an interactive console).
builder.Services.AddHostedService<ConsolePanel>();

var app = builder.Build();

// The web client is built into wwwroot (see client/vite.config.ts), so one URL serves everything.
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapStreamEndpoints();
app.MapFallbackToFile("index.html");

app.Lifetime.ApplicationStarted.Register(() => LogLanUrls(app, hosting, app.Services.GetRequiredService<AccessKey>()));

app.Run();

static void LogLanUrls(WebApplication app, HostingOptions hosting, AccessKey key)
{
    app.Logger.LogInformation("Senha de acesso desta execução: {AccessKey}", key.Value);

    foreach (var address in LocalCertificate.CurrentAddresses().Where(a => !System.Net.IPAddress.IsLoopback(a)))
    {
        app.Logger.LogInformation(
            "Abra em outro dispositivo da rede: https://{Address}:{HttpsPort} (com controle) ou http://{Address}:{HttpPort} (só vídeo e som)",
            address, hosting.HttpsPort, address, hosting.HttpPort);
    }
}
