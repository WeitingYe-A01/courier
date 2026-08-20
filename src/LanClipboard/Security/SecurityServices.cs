using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace LanClipboard.Security;

public static class SecurityServices
{
    public static string Sha256Hex(byte[] value) =>
        Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();

    public static string Sha256Hex(string value) => Sha256Hex(Encoding.UTF8.GetBytes(value));

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static X509Certificate2 GetOrCreateCertificate(Guid deviceId)
    {
        var subject = $"CN=LAN Clipboard {deviceId:D}";
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates
            .Find(X509FindType.FindBySubjectDistinguishedName, subject, false)
            .OfType<X509Certificate2>()
            .Where(c => c.HasPrivateKey && c.NotAfter > DateTime.UtcNow.AddDays(30))
            .OrderByDescending(c => c.NotAfter)
            .FirstOrDefault();
        if (existing is not null) return existing;

        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        foreach (var address in LocalIpv4Addresses()) san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddYears(3));
        var persisted = new X509Certificate2(generated.Export(X509ContentType.Pfx), (string?)null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        store.Add(persisted);
        return persisted;
    }

    public static IReadOnlyList<IPAddress> LocalIpv4Addresses() => NetworkInterface
        .GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
        .Select(a => a.Address)
        .Distinct()
        .ToArray();
}

public sealed class PairingCodeService
{
    private readonly object _gate = new();
    private string? _hash;
    private DateTimeOffset _expiresUtc;
    private int _failures;

    public (string Code, DateTimeOffset ExpiresUtc) Create()
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        lock (_gate)
        {
            _hash = SecurityServices.Sha256Hex(code);
            _expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5);
            _failures = 0;
        }
        return (code, _expiresUtc);
    }

    public bool Consume(string code)
    {
        lock (_gate)
        {
            if (_hash is null || DateTimeOffset.UtcNow > _expiresUtc || _failures >= 5) return false;
            var actual = Convert.FromHexString(SecurityServices.Sha256Hex(code));
            var expected = Convert.FromHexString(_hash);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                _failures++;
                return false;
            }
            _hash = null;
            return true;
        }
    }
}
