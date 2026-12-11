using System.Security.Cryptography;
using System.Text;

namespace LocalGaming.Server.Hosting;

/// <summary>
/// The password a browser must present to watch and play. A new random one is made every time the
/// server starts, so closing the server revokes every key handed out before.
/// A GUID carries 122 random bits: guessing it over the network is not practical.
/// </summary>
public sealed class AccessKey
{
    private readonly byte[] _bytes;

    public AccessKey()
    {
        Value = Guid.NewGuid().ToString("N");
        _bytes = Encoding.ASCII.GetBytes(Value);
    }

    public string Value { get; }

    /// <summary>Link that opens the page with the key already filled in (the part after # never reaches the server).</summary>
    public string LinkFor(string baseUrl) => $"{baseUrl}/#key={Value}";

    /// <summary>Checks an "Authorization: Bearer &lt;key&gt;" header in constant time.</summary>
    public bool IsAuthorized(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var presented = Encoding.ASCII.GetBytes(header[scheme.Length..].Trim());
        return CryptographicOperations.FixedTimeEquals(presented, _bytes);
    }
}
