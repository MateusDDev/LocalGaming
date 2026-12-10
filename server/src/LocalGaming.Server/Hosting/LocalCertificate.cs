using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace LocalGaming.Server.Hosting;

/// <summary>
/// A self-signed HTTPS certificate for the LAN. Browsers only expose the Gamepad API on secure
/// origins, and a LAN IP over plain HTTP is not one. Browsers will warn about it once per device
/// ("not trusted"); after the user proceeds, the page is HTTPS and the Gamepad API works.
/// </summary>
public static class LocalCertificate
{
    // Apple devices reject server certificates valid for more than 825 days, and browsers are moving
    // to ~398. It renews itself 30 days before expiry, so a short life costs nothing.
    private static readonly TimeSpan Validity = TimeSpan.FromDays(397);

    /// <summary>
    /// Loads the certificate from <paramref name="path"/>, or creates a new one when it is missing,
    /// expiring, or does not cover one of the machine's current LAN addresses (e.g. a new DHCP IP).
    /// </summary>
    public static X509Certificate2 GetOrCreate(string path, ILogger logger)
    {
        var addresses = CurrentAddresses();

        if (File.Exists(path))
        {
            var existing = X509CertificateLoader.LoadPkcs12FromFile(path, password: null,
                X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            var lifetime = existing.NotAfter - existing.NotBefore;
            if (existing.NotAfter > DateTime.Now.AddDays(30)
                && lifetime <= Validity + TimeSpan.FromDays(2)
                && Covers(existing, addresses))
            {
                return existing;
            }

            logger.LogInformation("HTTPS certificate is expiring, too long-lived or misses a current IP: creating a new one");
        }

        var certificate = Create(addresses);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12));
        logger.LogInformation("Created HTTPS certificate {Path} for {Addresses}", path, string.Join(", ", addresses));

        // Reload from the PFX so the private key is usable by SslStream on Windows.
        return X509CertificateLoader.LoadPkcs12FromFile(path, password: null,
            X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
    }

    private static X509Certificate2 Create(IReadOnlyList<IPAddress> addresses)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=LocalGaming ({Environment.MachineName})", key, HashAlgorithmName.SHA256);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddDnsName(Environment.MachineName);
        foreach (var address in addresses)
        {
            names.AddIpAddress(address);
        }

        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], false)); // server authentication

        var now = DateTimeOffset.Now;
        return request.CreateSelfSigned(now.AddDays(-1), now.Add(Validity));
    }

    private static bool Covers(X509Certificate2 certificate, IReadOnlyList<IPAddress> addresses)
    {
        var san = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (san is null)
        {
            return false;
        }

        var covered = san.EnumerateIPAddresses().ToHashSet();
        return addresses.All(covered.Contains);
    }

    /// <summary>Loopback plus the IPv4 address of every network adapter that is up and has a gateway.</summary>
    public static IReadOnlyList<IPAddress> CurrentAddresses() =>
    [
        IPAddress.Loopback,
        .. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback
                        && n.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .Distinct(),
    ];
}
