using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MSignEmulator.Signing;

namespace MSignEmulator.Certificates;

/// <summary>
/// Creates, on the first start, a private test CA, the HTTPS server certificate and a client certificate
/// for the demo system. Later starts reuse the CA and the demo certificate, so clients keep trusting them.
/// </summary>
public sealed class CertificateFiles
{
    public const string DemoPassword = "demo";

    private readonly Lock _issuing = new();
    private readonly Dictionary<(string, string), X509Certificate2> _signers = [];

    public required X509Certificate2 Ca { get; init; }
    public required X509Certificate2 Server { get; init; }
    public required X509Certificate2 Demo { get; init; }

    /// <summary>Certificate of the built-in time stamping authority.</summary>
    public required X509Certificate2 Timestamping { get; init; }

    /// <summary>DER-encoded revocation list of the test CA.</summary>
    public required byte[] RevocationList { get; init; }

    public static CertificateFiles LoadOrCreate(string dataPath, IEnumerable<string> serverNames, int revokedCertificates = 0)
    {
        var directory = Path.Combine(dataPath, "certs");
        Directory.CreateDirectory(directory);

        var caPath = Path.Combine(directory, "ca.pfx");
        var ca = Load(caPath) ?? Save(CreateCa(), caPath);
        File.WriteAllText(Path.Combine(directory, "ca.crt"), ca.ExportCertificatePem());

        var demoPath = Path.Combine(directory, "demo-system.pfx");
        var demo = Load(demoPath) ?? Save(Issue(ca, new("CN=msign-emulator demo system"), ClientAuth, []), demoPath);

        // Not stored: the names can change between starts, and clients trust the CA, not this certificate.
        using var server = Issue(ca, new("CN=localhost"), ServerAuth, ["localhost", "127.0.0.1", "::1", .. serverNames]);
        return new CertificateFiles
        {
            Ca = ca,
            Server = Reload(server),
            Demo = demo,
            Timestamping = Issue(ca, new("CN=msign-emulator TEST time stamping"), TimeStamping, []),
            RevocationList = CreateRevocationList(ca, revokedCertificates),
        };
    }

    /// <summary>
    /// Returns the certificate and the key of a fictional signer. The person's IDNP goes into the subject's serialNumber,
    /// with the prefix given as an example in the MSign provider specification.
    /// </summary>
    public X509Certificate2 GetSigner(Person person)
    {
        lock (_issuing)
        {
            if (!_signers.TryGetValue((person.Name, person.Idnp), out var certificate))
                _signers[(person.Name, person.Idnp)] = certificate = IssueSigner(person);
            return certificate;
        }
    }

    /// <summary>Whether this emulator issued the certificate and it was valid at the given time.</summary>
    public bool IsIssuedHere(X509Certificate2 certificate, DateTimeOffset at)
    {
        using var chain = new X509Chain
        {
            ChainPolicy =
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                CustomTrustStore = { Ca },
                RevocationMode = X509RevocationMode.NoCheck,
                VerificationTime = at.LocalDateTime,
                DisableCertificateDownloads = true,
            },
        };
        return chain.Build(certificate);
    }

    private X509Certificate2 IssueSigner(Person person)
    {
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName($"{person.Name} (msign-emulator TEST)");
        subject.Add("2.5.4.5", $"PNOMD-{person.Idnp}", System.Formats.Asn1.UniversalTagNumber.PrintableString);
        return Issue(Ca, subject.Build(), null, []);
    }

    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";
    private const string TimeStamping = "1.3.6.1.5.5.7.3.8";

    private static byte[] CreateRevocationList(X509Certificate2 ca, int revokedCertificates)
    {
        var builder = new CertificateRevocationListBuilder();
        for (var i = 0; i < revokedCertificates; i++) builder.AddEntry(CreateSerial(), DateTimeOffset.UtcNow.AddDays(-1));
        return builder.Build(
            ca, crlNumber: 1, nextUpdate: ca.NotAfter, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    internal static byte[] CreateSerial()
    {
        var number = RandomNumberGenerator.GetBytes(16);
        number[0] = (byte)(number[0] & 0x7F | 0x40); // positive, with no leading zero
        return number;
    }

    private static X509Certificate2 CreateCa()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=msign-emulator TEST CA (not for real use)", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
    }

    private static X509Certificate2 Issue(
        X509Certificate2 ca, X500DistinguishedName subject, string? usage, IReadOnlyCollection<string> names)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature
            | (usage is null or TimeStamping ? X509KeyUsageFlags.NonRepudiation : X509KeyUsageFlags.KeyEncipherment), true));
        if (usage is not null)
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usage)], critical: usage == TimeStamping));
        request.CertificateExtensions.Add(
            X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        if (names.Count > 0)
        {
            var san = new SubjectAlternativeNameBuilder();
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (IPAddress.TryParse(name, out var address)) san.AddIpAddress(address);
                else san.AddDnsName(name);
            }
            request.CertificateExtensions.Add(san.Build());
        }

        // macOS and iOS reject TLS server certificates valid for more than 825 days.
        var notAfter = usage == ServerAuth ? DateTimeOffset.UtcNow.AddDays(800) : ca.NotAfter;
        using var certificate = request.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), notAfter, CreateSerial());
        return certificate.CopyWithPrivateKey(key);
    }

    private static X509Certificate2? Load(string path) =>
        File.Exists(path) ? X509CertificateLoader.LoadPkcs12FromFile(path, DemoPassword, Exportable) : null;

    private static X509Certificate2 Save(X509Certificate2 certificate, string path)
    {
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, DemoPassword));
        return certificate;
    }

    // Windows cannot use an ephemeral key for TLS, so the key takes a round trip through PKCS#12.
    private static X509Certificate2 Reload(X509Certificate2 certificate) =>
        X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);

    private const X509KeyStorageFlags Exportable = X509KeyStorageFlags.Exportable;
}
