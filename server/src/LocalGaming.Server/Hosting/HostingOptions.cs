namespace LocalGaming.Server.Hosting;

public sealed class HostingOptions
{
    public const string SectionName = "Hosting";

    /// <summary>Plain HTTP: video and audio work, the controller does not (browsers need HTTPS for it).</summary>
    public int HttpPort { get; set; } = 5080;

    /// <summary>HTTPS with a self-signed certificate: needed for the Gamepad API on other devices.</summary>
    public int HttpsPort { get; set; } = 5443;

    /// <summary>Where the self-signed certificate is kept. Empty: %LOCALAPPDATA%\LocalGaming\https.pfx.</summary>
    public string? CertificatePath { get; set; }

    public string ResolveCertificatePath() => string.IsNullOrWhiteSpace(CertificatePath)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalGaming", "https.pfx")
        : CertificatePath;
}
