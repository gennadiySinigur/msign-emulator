using System.Net;
using System.Net.Http.Json;
using System.ServiceModel;
using System.Text;
using System.Text.Json;
using Egov.Integrations.MSign.Soap;

namespace MSignEmulator.Tests;

/// <summary>Commands that end one request, without a browser.</summary>
public sealed class ControlApiTests(EmulatorFixture emulator) : IDisposable
{
    private const string Ana = "2000000000001";
    private const string Ion = "2000000000002";

    private readonly ControlApiClient _api = new(emulator);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData("Success", SignStatus.Success, null)]
    [InlineData("Cancelled", SignStatus.Failure, "Cancelled")]
    [InlineData("WrongPin", SignStatus.Failure, "WrongPin")]
    [InlineData("SignerMismatch", SignStatus.Failure, "SignerMismatch")]
    [InlineData("Expired", SignStatus.Expired, null)]
    public async Task Request_is_completed_on_command(string outcome, SignStatus status, string? reason)
    {
        var id = await _api.PostAsync();

        var answer = await _api.SendAsync($"requests/{id}/complete", new { outcome });

        Assert.Equal(status.ToString(), answer.GetProperty("status").GetString());
        Assert.Equal(reason, answer.TryGetProperty("failureReason", out var value) ? value.GetString() : null);
        var response = await _api.Client.GetSignResponseAsync(id, "en");
        Assert.Equal(status, response.Status);
        Assert.Equal(status == SignStatus.Success, response.Results?.Single().Signature.Length > 0);
    }

    [Theory]
    [InlineData(null, null, Ana, "Success")]  // the first test person
    [InlineData(Ion, null, Ion, "Success")]   // the expected signer
    [InlineData(null, Ion, Ion, "Success")]
    [InlineData(Ana, Ion, null, "Failure")]   // a mismatch is found as on the page
    public async Task Signer_is_chosen(string? expected, string? signer, string? signedBy, string status)
    {
        var id = await _api.PostAsync(expected);

        var answer = await _api.SendAsync($"requests/{id}/complete", new { outcome = "success", signer });

        Assert.Equal(status, answer.GetProperty("status").GetString());
        Assert.Equal(signedBy, answer.TryGetProperty("signedBy", out var value) ? value.GetString() : null);
    }

    [Fact]
    public async Task Request_cannot_be_completed_twice()
    {
        var id = await _api.PostAsync();
        await _api.SendAsync($"requests/{id}/complete", new { outcome = "Cancelled" });

        await _api.SendAsync($"requests/{id}/complete", new { outcome = "Success" }, HttpStatusCode.Conflict);

        Assert.Equal(SignStatus.Failure, (await _api.Client.GetSignResponseAsync(id, "en")).Status);
    }

    [Theory]
    [InlineData("requests/00000000000000000000000000000000/complete", """{"outcome":"Success"}""", HttpStatusCode.NotFound)]
    [InlineData("requests/x/complete", """{}""", HttpStatusCode.BadRequest)]
    [InlineData("requests/x/complete", """{"outcome":"Success","signer":"12"}""", HttpStatusCode.BadRequest)]
    [InlineData("requests/x/complete", """{"outcome":"Expired","signer":"2000000000001"}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Nothing"}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":7}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Success","fault":"InvalidParameter"}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Success","delay":5}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Success","delayMs":-1}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Success","uses":0}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", """{"outcome":"Success","clientSystem":"nobody"}""", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", "null", HttpStatusCode.BadRequest)]
    [InlineData("scenarios", "{", HttpStatusCode.BadRequest)]
    public async Task Wrong_command_is_refused_with_a_reason(string path, string json, HttpStatusCode status)
    {
        using var response = await _api.Http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"), Cancel);

        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        Assert.NotEmpty(problem.GetProperty("detail").GetString()!);
    }

    [Fact]
    public async Task Command_that_a_web_page_could_send_is_refused()
    {
        using var response = await _api.Http.PostAsync(
            "scenarios", new StringContent("""{"outcome":"Success"}""", Encoding.UTF8, "text/plain"), Cancel);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty((await _api.Http.GetFromJsonAsync<JsonElement>("scenarios", Cancel)).EnumerateArray());
    }
}

/// <summary>Calls the emulator as an application, and its control API as a test.</summary>
internal sealed class ControlApiClient : IDisposable
{
    public ControlApiClient(EmulatorFixture emulator)
    {
        Client = emulator.CreateClient();
        Http = emulator.CreateHttpClient();
        Http.BaseAddress = new Uri(emulator.WebAddress, "/_emulator/");
    }

    public IMSignSoapClient Client { get; }
    public HttpClient Http { get; }

    public void Dispose() => Http.Dispose();

    public Task<string> PostAsync(string? expectedSigner = null)
    {
        var request = SoapContractTests.HashRequest();
        if (expectedSigner is not null) request.ExpectedSigner = new ExpectedSigner { ID = expectedSigner };
        return Client.PostSignRequestAsync(request);
    }

    public async Task<JsonElement> SendAsync(string path, object body, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await Http.PostAsJsonAsync(path, body, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }
}
