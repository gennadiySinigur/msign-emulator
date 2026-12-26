using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Web;
using Egov.Integrations.MSign.Soap;
using Microsoft.Playwright;

namespace MSignEmulator.Tests;

/// <summary>Walks through the signing page in a real browser, as cases 01-04 of the MSign test plan describe.</summary>
public sealed class SigningPageTests(EmulatorFixture emulator, BrowserFixture browser)
    : IClassFixture<BrowserFixture>, IAsyncLifetime
{
    private const string App = "https://app.test/callback";
    private const string Expected = "2000000000001";

    private readonly IMSignSoapClient _client = emulator.CreateClient();
    private readonly TaskCompletionSource<string> _callback = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IPage _page = null!;

    public async ValueTask InitializeAsync()
    {
        _page = await browser.Instance.NewPageAsync(new() { IgnoreHTTPSErrors = true });
        _page.SetDefaultTimeout(10_000);

        // Plays the application: records the form that the emulator posts to ReturnUrl.
        await _page.RouteAsync("https://app.test/**", async route =>
        {
            if (route.Request.Method == "POST") _callback.TrySetResult(route.Request.PostData ?? "");
            await route.FulfillAsync(new() { ContentType = "text/html", Body = "<h1>Application</h1>" });
        });
    }

    public async ValueTask DisposeAsync() => await _page.CloseAsync();

    [Fact]
    public async Task Quick_signature_returns_to_the_application()
    {
        var id = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(Redirect(id, relayState: "a&b=ă \"<1>"));

        await Button("Sign").ClickAsync();

        await AssertCallbackAsync(id, "a&b=ă \"<1>");
        var response = await _client.GetSignResponseAsync(id, "en");
        Assert.Equal(SignStatus.Success, response.Status);
        Assert.Null(response.Message);
        var result = Assert.Single(response.Results);
        Assert.Equal("a", result.CorrelationID);
        Assert.NotEmpty(result.Signature);
        using var certificate = X509CertificateLoader.LoadCertificate(result.Certificate);
        Assert.Contains(Expected, certificate.Subject);
    }

    /// <summary>Cases 05 and 06: a signature is verified, first as it is, then with changed data.</summary>
    [Theory]
    [InlineData(ContentType.Hash)]
    [InlineData(ContentType.Pdf)]
    public async Task Signature_can_be_verified(ContentType type)
    {
        var request = SoapContractTests.HashRequest();
        request.ContentType = type;
        if (type == ContentType.Pdf) request.Contents[0].Content = TestPdf.Create();
        var id = await _client.PostSignRequestAsync(request);
        await _page.GotoAsync(Redirect(id));
        await Button("Sign").ClickAsync();
        await AssertCallbackAsync(id, "state");
        var signed = (await _client.GetSignResponseAsync(id, "en")).Results.Single();

        var valid = await VerifyAsync(signed.Signature, request.Contents[0].Content);
        Assert.True(valid.SignaturesValid);
        Assert.Equal("The signature is valid", valid.Message);
        var certificate = Assert.Single(valid.Certificates);
        Assert.True(certificate.SignatureValid);
        Assert.Equal(signed.Certificate, certificate.Certificate);
        Assert.Contains(Expected, certificate.Subject);
        Assert.Equal(DateTime.UtcNow, certificate.SignedAt!.Value.ToUniversalTime(), TimeSpan.FromMinutes(1));

        var changedHash = System.Security.Cryptography.SHA256.HashData("changed"u8);
        var changedPdf = type == ContentType.Pdf ? [.. signed.Signature, (byte)'\n'] : signed.Signature;
        var invalid = await VerifyAsync(changedPdf, changedHash);
        Assert.False(invalid.SignaturesValid);
        Assert.Equal("The signature is not valid", invalid.Message);
        Assert.False(Assert.Single(invalid.Certificates).SignatureValid);

        async Task<VerificationResult> VerifyAsync(byte[] signature, byte[] content) =>
            (await _client.VerifySignaturesAsync(new VerificationRequest
            {
                SignedContentType = type,
                Language = "en",
                Contents = [new VerificationContent { Signature = signature, Content = type == ContentType.Hash ? content : null }],
            })).Results.Single();
    }

    [Fact]
    public async Task Mobile_signature_needs_the_pin()
    {
        var id = await _client.PostSignRequestAsync(ExpectedSignerRequest());
        await _page.GotoAsync(Redirect(id));
        Assert.Equal(Expected, await _page.GetByLabel("IDNP").InputValueAsync());
        await _page.GetByLabel("Phone number").FillAsync("+373 (69) 123-456");
        await Button("Continue").ClickAsync();

        var code = await _page.Locator("#code").InnerTextAsync();
        Assert.Matches("^[0-9]{4}$", code);
        Assert.Contains(code, await _page.Locator(".phone").InnerTextAsync());

        await PinAsync("9999");
        await Assertions.Expect(_page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Wrong PIN. Attempts left: 2");
        Assert.Equal(SignStatus.Pending, (await _client.GetSignResponseAsync(id, "en")).Status);

        await PinAsync("1234");
        await AssertCallbackAsync(id, "state");
        Assert.Equal(SignStatus.Success, (await _client.GetSignResponseAsync(id, "en")).Status);
    }

    [Fact]
    public async Task Third_wrong_pin_fails_the_request()
    {
        var id = await _client.PostSignRequestAsync(ExpectedSignerRequest());
        await _page.GotoAsync(Redirect(id, instrument: "mobile", msisdn: "37369123456"));

        for (var i = 0; i < 3; i++) await PinAsync("9999");

        await AssertFailureAsync(id, "A wrong PIN was entered too many times.");
    }

    [Fact]
    public async Task Refusal_shows_the_reason_and_then_returns()
    {
        var id = await _client.PostSignRequestAsync(ExpectedSignerRequest());
        await _page.GotoAsync(Redirect(id, instrument: "mobile", msisdn: "37369123456"));

        await Button("Decline").ClickAsync();

        await AssertFailureAsync(id, "The user refused to sign.");
    }

    [Fact]
    public async Task Another_signer_fails_the_request()
    {
        var id = await _client.PostSignRequestAsync(ExpectedSignerRequest());
        await _page.GotoAsync(Redirect(id));
        await _page.GetByLabel("Test person").SelectOptionAsync("2000000000002");

        await Button("Sign").ClickAsync();

        await AssertFailureAsync(id, "The signer is not the expected person.");
    }

    [Fact]
    public async Task Expired_request_does_not_return_to_the_application()
    {
        var id = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(Redirect(id));

        await Button("Mark as expired").ClickAsync();

        await Assertions.Expect(_page.GetByText("The sign request has expired.")).ToBeVisibleAsync();
        await Assertions.Expect(_page.Locator("#callback")).ToHaveCountAsync(0);
        Assert.Equal(SignStatus.Expired, (await _client.GetSignResponseAsync(id, "en")).Status);
    }

    [Fact]
    public async Task Signing_can_be_started_again_from_the_application()
    {
        var first = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(App);
        await _page.GotoAsync(Redirect(first));
        await _page.GoBackAsync();
        await Assertions.Expect(_page.GetByText("Application")).ToBeVisibleAsync();

        var second = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(Redirect(second));
        await Button("Sign").ClickAsync();

        await AssertCallbackAsync(second, "state");
        Assert.Equal(SignStatus.Pending, (await _client.GetSignResponseAsync(first, "en")).Status);
    }

    [Fact]
    public async Task Request_can_be_opened_with_a_form_post()
    {
        var id = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(App);
        await _page.SetContentAsync($"""
            <form method="post" action="{new Uri(emulator.WebAddress, id.ToUpperInvariant())}">
              <input name="ReturnUrl" value="{App}"><input name="RelayState" value="posted"><input name="lang" value="en">
              <button>Go</button>
            </form>
            """);
        await Button("Go").ClickAsync();
        await Button("Sign").ClickAsync();

        await AssertCallbackAsync(id, "posted");
    }

    [Fact]
    public async Task Language_can_be_changed_on_the_page()
    {
        var id = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        await _page.GotoAsync(Redirect(id));

        await _page.GetByRole(AriaRole.Link, new() { Name = "RU" }).ClickAsync();
        await Assertions.Expect(Button("Подписать")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "RO" }).ClickAsync();
        await Assertions.Expect(Button("Semnează")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/callback")]
    [InlineData("")]
    public async Task Unusable_return_address_is_rejected(string returnUrl)
    {
        var id = await _client.PostSignRequestAsync(SoapContractTests.HashRequest());
        var response = await _page.GotoAsync(
            new Uri(emulator.WebAddress, $"{id}?ReturnUrl={Uri.EscapeDataString(returnUrl)}").ToString());

        Assert.Equal((int)HttpStatusCode.BadRequest, response!.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/sign")]
    [InlineData("/sign?handler=Confirm")]
    [InlineData("/result")]
    public async Task Unknown_request_is_not_found(string suffix)
    {
        var response = await _page.GotoAsync(new Uri(emulator.WebAddress, Guid.NewGuid().ToString("N") + suffix).ToString());

        Assert.Equal((int)HttpStatusCode.NotFound, response!.Status);
    }

    private static SignRequest ExpectedSignerRequest()
    {
        var request = SoapContractTests.HashRequest();
        request.ExpectedSigner = new ExpectedSigner { ID = Expected };
        return request;
    }

    // The address is built by the official client, as an application would do it.
    private string Redirect(string id, string relayState = "state", string? instrument = null, string? msisdn = null) =>
        _client.BuildRedirectAddress(id, App, relayState, "en", instrument, msisdn);

    private ILocator Button(string name) => _page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task PinAsync(string pin)
    {
        await _page.GetByLabel("PIN", new() { Exact = true }).FillAsync(pin);
        await Button("Accept").ClickAsync();
    }

    private async Task AssertCallbackAsync(string id, string relayState)
    {
        var form = HttpUtility.ParseQueryString(await _callback.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(["RequestID", "RelayState"], form.AllKeys);
        Assert.Equal(id, form["RequestID"]);
        Assert.Equal(relayState, form["RelayState"]);
    }

    private async Task AssertFailureAsync(string id, string reason)
    {
        await Assertions.Expect(_page.GetByText(reason)).ToBeVisibleAsync();
        Assert.False(_callback.Task.IsCompleted);
        await Button("OK").ClickAsync();
        await AssertCallbackAsync(id, "state");

        var response = await _client.GetSignResponseAsync(id, "en");
        Assert.Equal(SignStatus.Failure, response.Status);
        Assert.Equal(reason, response.Message);
        Assert.Null(response.Results);
    }
}

public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright _playwright = null!;

    public IBrowser Instance { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        Instance = await _playwright.Chromium.LaunchAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Instance.DisposeAsync();
        _playwright.Dispose();
    }
}
