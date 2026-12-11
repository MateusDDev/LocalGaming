using LocalGaming.Server.Hosting;
using LocalGaming.Server.Streaming.WebRtc;
using Microsoft.Extensions.Options;

namespace LocalGaming.Server.Api;

/// <summary>
/// Signaling in the shape of WHEP (WebRTC-HTTP Egress Protocol, RFC 9725):
/// POST an SDP offer, receive the SDP answer; DELETE the session to leave.
/// Following the standard keeps the door open for other WHEP players and native clients.
/// Both calls need the access key as "Authorization: Bearer &lt;key&gt;" (WHEP's own auth scheme).
/// </summary>
public static class StreamEndpoints
{
    private const string SdpContentType = "application/sdp";

    public static IEndpointRouteBuilder MapStreamEndpoints(this IEndpointRouteBuilder app)
    {
        // Lets a page opened over plain HTTP point the user to the HTTPS address (needed for controllers).
        app.MapGet("/api/info", (IOptions<HostingOptions> hosting) => Results.Ok(new { hosting.Value.HttpsPort }));

        var group = app.MapGroup("/api/whep");

        group.MapPost("/", async (HttpRequest request, WebRtcSessionManager sessions, AccessKey key, ILoggerFactory loggers, IConfiguration configuration) =>
        {
            if (!key.IsAuthorized(request))
            {
                loggers.CreateLogger("LocalGaming.Access").LogWarning(
                    "Connection refused from {Address}: missing or wrong access key", request.HttpContext.Connection.RemoteIpAddress);
                return Results.Text("Senha de acesso ausente ou incorreta.", statusCode: StatusCodes.Status401Unauthorized);
            }

            using var reader = new StreamReader(request.Body);
            var offer = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(offer))
            {
                return Results.BadRequest("Empty SDP offer.");
            }

            try
            {
                var acceptInput = !IsThisPc(request.HttpContext.Connection.RemoteIpAddress)
                    || configuration.GetValue("Input:AcceptFromThisPc", false);
                var (sessionId, answer) = await sessions.CreateAsync(offer, acceptInput);
                return Results.Text(answer, SdpContentType, statusCode: StatusCodes.Status201Created)
                    .WithLocation($"/api/whep/{sessionId}");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        group.MapDelete("/{sessionId}", async (string sessionId, HttpRequest request, WebRtcSessionManager sessions, AccessKey key) =>
            !key.IsAuthorized(request) ? Results.Unauthorized()
            : await sessions.CloseAsync(sessionId) ? Results.NoContent()
            : Results.NotFound());

        return app;
    }

    private static bool IsThisPc(System.Net.IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return System.Net.IPAddress.IsLoopback(address) || LocalCertificate.CurrentAddresses().Contains(address);
    }

    private static IResult WithLocation(this IResult result, string location) => new LocationResult(result, location);

    private sealed class LocationResult(IResult inner, string location) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.Location = location;
            return inner.ExecuteAsync(httpContext);
        }
    }
}
