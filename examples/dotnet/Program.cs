using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceModel.Security;
using System.Text;
using Egov.Integrations.MSign.Soap;

var builder = WebApplication.CreateBuilder(args);
string?[] certificates = [builder.Configuration["Certificate:Path"], builder.Configuration["EmulatorCa"]];
if (certificates.Any(path => !string.IsNullOrEmpty(path) && !File.Exists(path)))
{
    Console.Error.WriteLine("""
        The emulator certificates are missing. Start the emulator, then run in this folder:
          docker cp msign-emulator:/data/certs ../certs
        """);
    return 1;
}

builder.Services.AddSystemCertificate(builder.Configuration.GetSection("Certificate"));
builder.Services.AddMSignSoapClient(builder.Configuration.GetSection("MSignSoap"));
var app = builder.Build();

var msign = app.Services.GetRequiredService<IMSignSoapClient>();
// Only for the emulator: trust its CA in this client, without changing the trust store of the machine.
// With the real MSign, leave EmulatorCa out.
if (app.Configuration["EmulatorCa"] is { Length: > 0 } caPath)
{
    ((MSignClient)msign).ClientCredentials.ServiceCertificate.SslCertificateAuthentication = new()
    {
        CertificateValidationMode = X509CertificateValidationMode.Custom,
        CustomCertificateValidator = new EmulatorCaValidator(X509CertificateLoader.LoadCertificateFromFile(caPath)),
    };
}

// Sign requests that wait for the return of the browser, by RelayState. MSign returns the user with a POST from another
// site, and browsers do not attach SameSite=Lax cookies to it. So the state is found by RelayState, not by a cookie.
var pending = new ConcurrentDictionary<string, (string RequestId, byte[] Hash)>();

app.MapGet("/", () => Page("""
    <form method="post" action="/sign">
      <p><textarea name="text" rows="4" cols="50">I agree to the terms.</textarea></p>
      <button>Sign with MSign</button>
    </form>
    """));

app.MapPost("/sign", async (HttpRequest http) =>
{
    var text = (await http.ReadFormAsync())["text"].ToString();
    var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
    var requestId = await msign.PostSignRequestAsync(new SignRequest
    {
        ShortContentDescription = "Text from the example application",
        ContentType = ContentType.Hash,
        Contents = [new SignContent { Content = hash, Name = "text.txt" }],
    });

    var relayState = Guid.NewGuid().ToString();
    pending[relayState] = (requestId, hash);
    return Results.Redirect(msign.BuildRedirectAddress(requestId, "/callback", relayState, "en"));
});

app.MapPost("/callback", async (HttpRequest http) =>
{
    // The browser brings these values, so they only select a request. The result comes from MSign itself.
    var form = await http.ReadFormAsync();
    if (!pending.TryRemove(form["RelayState"].ToString(), out var request) || request.RequestId != form["RequestID"])
        return Page("<p>Unknown sign request.</p>", 400);

    var response = await msign.GetSignResponseAsync(request.RequestId, "en");
    if (response.Status != SignStatus.Success)
        return Page($"<p>Not signed: {response.Status}. {WebUtility.HtmlEncode(response.Message)}</p>");

    var signature = response.Results.Single().Signature;
    var verified = (await msign.VerifySignaturesAsync(new VerificationRequest
    {
        SignedContentType = ContentType.Hash,
        Language = "en",
        Contents = [new VerificationContent { Content = request.Hash, Signature = signature }],
    })).Results.Single();

    return Page($"""
        <p>{WebUtility.HtmlEncode(verified.Message)}</p>
        <p>Signer: {WebUtility.HtmlEncode(verified.Certificates?.FirstOrDefault()?.Subject)}</p>
        """);
});

app.Run();
return 0;

static IResult Page(string body, int status = 200) => Results.Content(
    $"<!doctype html><html lang=\"en\"><title>MSign example</title><h1>MSign example</h1>{body}<p><a href=\"/\">Start again</a></p></html>",
    "text/html", Encoding.UTF8, status);

sealed class EmulatorCaValidator(X509Certificate2 ca) : System.IdentityModel.Selectors.X509CertificateValidator
{
    public override void Validate(X509Certificate2 certificate)
    {
        using var chain = new X509Chain
        {
            ChainPolicy =
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                CustomTrustStore = { ca },
                RevocationMode = X509RevocationMode.NoCheck,
            },
        };
        if (!chain.Build(certificate))
            throw new System.IdentityModel.Tokens.SecurityTokenValidationException(
                "The server certificate was not issued by the emulator. Copy the certificates again.");
    }
}
