using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Containers;

namespace MSignEmulator.Testcontainers;

/// <summary>A running MSign emulator, with methods for its control API.</summary>
public sealed class MSignEmulatorContainer : DockerContainer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly SemaphoreSlim _creatingClient = new(1);
    private HttpClient? _client;
    private Uri? _clientAddress;

    internal MSignEmulatorContainer(MSignEmulatorConfiguration configuration) : base(configuration) { }

    /// <summary>Address of the SOAP service: <c>ApiAddress</c> of the official client.</summary>
    public Uri ApiAddress => new($"https://{Hostname}:{GetMappedPublicPort(MSignEmulatorBuilder.ApiPort)}/MSign.svc");

    /// <summary>Address of the signing page: <c>FrontendAddress</c> of the official client.</summary>
    public Uri FrontendAddress => new($"https://{Hostname}:{GetMappedPublicPort(MSignEmulatorBuilder.WebPort)}");

    /// <summary>Test CA certificate. The application under test must trust it.</summary>
    public async Task<X509Certificate2> GetCaCertificateAsync(CancellationToken cancellationToken = default) =>
        new(await ReadFileAsync("/data/certs/ca.crt", cancellationToken));

    /// <summary>
    /// PKCS #12 file with the client certificate of the ready-made system <c>demo-system</c>. The password is <c>demo</c>.
    /// </summary>
    public Task<byte[]> GetClientPfxAsync(CancellationToken cancellationToken = default) =>
        ReadFileAsync("/data/certs/demo-system.pfx", cancellationToken);

    /// <summary>The client certificate from <see cref="GetClientPfxAsync" />, with its private key.</summary>
    public async Task<X509Certificate2> GetClientCertificateAsync(CancellationToken cancellationToken = default) =>
        new(await GetClientPfxAsync(cancellationToken), "demo");

    /// <summary>Ends a pending request now, without a person.</summary>
    /// <param name="requestId">The ID that <c>PostSignRequest</c> returned.</param>
    /// <param name="outcome">How the request ends.</param>
    /// <param name="signer">IDNP of the signer; by default the expected signer, or the first test person.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task CompleteAsync(
        string requestId, SigningOutcome outcome, string? signer = null, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"requests/{Uri.EscapeDataString(requestId)}/complete",
            new { outcome, signer }, cancellationToken);

    /// <summary>Prepares what happens to requests that are posted later.</summary>
    public Task AddScenarioAsync(SigningScenario scenario, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, "scenarios", scenario, cancellationToken);

    /// <summary>Removes all scenarios.</summary>
    public Task ClearScenariosAsync(CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Delete, "scenarios", null, cancellationToken);

    /// <inheritdoc />
    protected override ValueTask DisposeAsyncCore()
    {
        _client?.Dispose();
        return base.DisposeAsyncCore();
    }

    private async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(cancellationToken);
        using var request = new HttpRequestMessage(method, new Uri(FrontendAddress, $"/_emulator/{path}"))
        {
            Content = body is null ? null : JsonContent.Create(body, options: Json),
        };
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"MSign emulator: {await response.Content.ReadAsStringAsync(cancellationToken)}", null, response.StatusCode);
    }

    private async Task<HttpClient> GetClientAsync(CancellationToken cancellationToken)
    {
        await _creatingClient.WaitAsync(cancellationToken);
        try
        {
            // The address changes when the container is restarted.
            if (_client is not null && _clientAddress == FrontendAddress) return _client;
            _client?.Dispose();
            _clientAddress = FrontendAddress;
            return _client = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                SslOptions =
                {
                    CertificateChainPolicy = new X509ChainPolicy
                    {
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                        CustomTrustStore = { await GetCaCertificateAsync(cancellationToken) },
                        RevocationMode = X509RevocationMode.NoCheck,
                    },
                },
            });
        }
        finally
        {
            _creatingClient.Release();
        }
    }
}
