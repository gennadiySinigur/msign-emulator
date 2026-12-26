using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceModel.Security;
using Egov.Integrations.MSign.Soap;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MSignEmulator;
using MSignEmulator.Certificates;
using MSignEmulator.Tests;

[assembly: AssemblyFixture(typeof(EmulatorFixture))]

namespace MSignEmulator.Tests;

/// <summary>Runs the emulator on a free port and talks to it through the official eGov client.</summary>
public sealed class EmulatorFixture : IAsyncLifetime
{
    private readonly string _dataPath = Directory.CreateTempSubdirectory("msign-emulator-").FullName;
    private WebApplication _app = null!;
    private X509Certificate2 _ca = null!;

    public string[] ExtraArguments { get; init; } = [];
    public string DatabasePath => Path.Combine(_dataPath, "msign-emulator.db");
    public Uri Address { get; private set; } = null!;
    public Uri WebAddress { get; private set; } = null!;
    public X509Certificate2 DemoSystem { get; private set; } = null!;
    public X509Certificate2 OtherSystem { get; } = SelfSigned("other-system");
    public X509Certificate2 UnknownSystem { get; } = SelfSigned("unknown-system");

    public async ValueTask InitializeAsync()
    {
        _app = EmulatorHost.Create(
        [
            "--Emulator:Port=0",
            "--Emulator:WebPort=0",
            $"--Emulator:DataPath={_dataPath}",
            "--Emulator:Systems:0:Name=other-system",
            $"--Emulator:Systems:0:CertificateSerial={OtherSystem.SerialNumber}",
            .. ExtraArguments,
        ]);
        await _app.StartAsync();
        Address = LocalAddress(_app.Urls.First());
        WebAddress = LocalAddress(_app.Urls.Last());

        // Read the files a real user would copy into their application.
        var certs = Path.Combine(_dataPath, "certs");
        _ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(certs, "ca.crt"));
        DemoSystem = X509CertificateLoader.LoadPkcs12FromFile(
            Path.Combine(certs, "demo-system.pfx"), CertificateFiles.DemoPassword);
    }

    public IMSignSoapClient CreateClient(X509Certificate2? certificate = null) =>
        CreateClient(new Uri(Address, "MSign.svc"), WebAddress, certificate ?? DemoSystem, _ca);

    public static IMSignSoapClient CreateClient(Uri api, Uri frontend, X509Certificate2 certificate, X509Certificate2 ca)
    {
        var services = new ServiceCollection();
        services.AddMSignSoapClient(options =>
        {
            options.ApiAddress = api;
            options.FrontendAddress = frontend;
            options.ServiceRootUrl = new Uri("https://localhost:5001");
            options.SystemCertificate = certificate;
        });
        var client = services.BuildServiceProvider().GetRequiredService<IMSignSoapClient>();

        // Trust the emulator CA for this client only, without touching the machine's trust store.
        ((MSignClient)client).ClientCredentials.ServiceCertificate.SslCertificateAuthentication =
            new X509ServiceCertificateAuthentication
            {
                CertificateValidationMode = X509CertificateValidationMode.Custom,
                CustomCertificateValidator = new CaValidator(ca),
            };
        return client;
    }

    public HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        SslOptions =
        {
            CertificateChainPolicy = Policy(_ca),
        },
    }) { BaseAddress = Address };

    /// <summary>Stops the emulator and starts it again with the same data. Ports change.</summary>
    public async Task RestartAsync(Action? whileStopped = null)
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        whileStopped?.Invoke();
        await InitializeAsync();
    }

    private static Uri LocalAddress(string url) =>
        new UriBuilder("https", "localhost", new Uri(url.Replace("[::]", "localhost")).Port).Uri;

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools(); // Windows cannot delete a file that is still open
        Directory.Delete(_dataPath, recursive: true);
    }

    private static X509ChainPolicy Policy(X509Certificate2 ca) => new()
    {
        TrustMode = X509ChainTrustMode.CustomRootTrust,
        CustomTrustStore = { ca },
        RevocationMode = X509RevocationMode.NoCheck,
    };

    private static X509Certificate2 SelfSigned(string name)
    {
        using var key = RSA.Create(2048);
        using var certificate = new CertificateRequest(
                $"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }

    private sealed class CaValidator(X509Certificate2 ca) : System.IdentityModel.Selectors.X509CertificateValidator
    {
        public override void Validate(X509Certificate2 certificate)
        {
            using var chain = new X509Chain { ChainPolicy = Policy(ca) };
            if (!chain.Build(certificate))
                throw new InvalidOperationException("The server certificate was not issued by the emulator CA.");
        }
    }
}
