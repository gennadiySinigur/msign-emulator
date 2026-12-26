using System.Net.Http.Json;
using System.ServiceModel;
using System.Text.Json;
using Egov.Integrations.MSign.Soap;

namespace MSignEmulator.Tests;

/// <summary>Scenarios and lists affect every request, so each test has its own emulator.</summary>
public sealed class ScenarioTests : IAsyncLifetime
{
    private readonly EmulatorFixture _emulator = new();
    private ControlApiClient _api = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _emulator.InitializeAsync();
        _api = new ControlApiClient(_emulator);
    }

    public async ValueTask DisposeAsync()
    {
        _api.Dispose();
        await _emulator.DisposeAsync();
    }

    [Fact]
    public async Task Limited_scenarios_go_first_and_in_order()
    {
        await _api.SendAsync("scenarios", new { outcome = "Success" });
        await _api.SendAsync("scenarios", new { outcome = "Cancelled", uses = 2 });
        await _api.SendAsync("scenarios", new { outcome = "Expired", uses = 1 });

        var statuses = new List<SignStatus>();
        for (var i = 0; i < 5; i++) statuses.Add((await _api.Client.GetSignResponseAsync(await _api.PostAsync(), "en")).Status);

        Assert.Equal(
            [SignStatus.Failure, SignStatus.Failure, SignStatus.Expired, SignStatus.Success, SignStatus.Success], statuses);
    }

    [Fact]
    public async Task Limited_scenario_is_not_used_more_often_by_parallel_requests()
    {
        await _api.SendAsync("scenarios", new { outcome = "Cancelled", uses = 3 });

        var ids = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _api.PostAsync()));

        var statuses = await Task.WhenAll(ids.Select(async id => (await _api.Client.GetSignResponseAsync(id, "en")).Status));
        Assert.Equal(3, statuses.Count(s => s == SignStatus.Failure));
        Assert.Equal(7, statuses.Count(s => s == SignStatus.Pending));
    }

    [Fact]
    public async Task Scenario_applies_only_to_its_system_until_it_is_removed()
    {
        await _api.SendAsync("scenarios", new { outcome = "Success", clientSystem = "other-system" });
        var other = _emulator.CreateClient(_emulator.OtherSystem);

        Assert.Equal(SignStatus.Pending, (await _api.Client.GetSignResponseAsync(await _api.PostAsync(), "en")).Status);
        var id = await other.PostSignRequestAsync(SoapContractTests.HashRequest());
        Assert.Equal(SignStatus.Success, (await other.GetSignResponseAsync(id, "en")).Status);

        (await _api.Http.DeleteAsync("scenarios", Cancel)).EnsureSuccessStatusCode();
        id = await other.PostSignRequestAsync(SoapContractTests.HashRequest());
        Assert.Equal(SignStatus.Pending, (await other.GetSignResponseAsync(id, "en")).Status);
    }

    [Fact]
    public async Task Delayed_scenario_leaves_the_request_pending_for_a_while()
    {
        await _api.SendAsync("scenarios", new { outcome = "Success", delayMs = 1500 });
        var id = await _api.PostAsync();

        Assert.Equal(SignStatus.Pending, (await _api.Client.GetSignResponseAsync(id, "en")).Status);
        await Task.Delay(1600, Cancel);
        Assert.Equal(SignStatus.Success, (await _api.Client.GetSignResponseAsync(id, "en")).Status);
    }

    [Theory]
    [InlineData("AuthenticationFailed")]
    [InlineData("AuthorizationFailed")]
    [InlineData("InvalidParameter")]
    [InlineData("RequestNotFound")]
    public async Task Fault_scenario_fails_one_request(string code)
    {
        await _api.SendAsync("scenarios", new { fault = code, uses = 1 });

        var fault = await Assert.ThrowsAnyAsync<FaultException>(() => _api.PostAsync());

        Assert.Equal(code, fault.Code.Name);
        Assert.NotEmpty(await _api.PostAsync());
    }

    [Fact]
    public async Task Default_outcome_needs_no_commands()
    {
        await using var emulator = new EmulatorFixture { ExtraArguments = ["--Emulator:DefaultOutcome=Success"] };
        await emulator.InitializeAsync();
        var client = emulator.CreateClient();

        var id = await client.PostSignRequestAsync(SoapContractTests.HashRequest());

        Assert.Equal(SignStatus.Success, (await client.GetSignResponseAsync(id, "en")).Status);
    }

    [Fact]
    public async Task Browser_returns_from_a_request_that_a_scenario_has_ended()
    {
        await _api.SendAsync("scenarios", new { outcome = "Success" });
        var id = await _api.PostAsync();
        using var web = _emulator.CreateHttpClient();
        web.BaseAddress = _emulator.WebAddress;

        var page = await web.GetStringAsync($"/{id}?ReturnUrl=https%3A%2F%2Fapp.test%2Fcallback&RelayState=state-1", Cancel);

        Assert.Contains("action=\"https://app.test/callback\"", page);
        Assert.Contains("value=\"state-1\"", page);
        Assert.Contains($"value=\"{id}\"", page);
    }

    [Fact]
    public async Task Requests_are_listed_with_their_current_status()
    {
        var first = await _api.PostAsync();
        await _api.SendAsync("scenarios", new { outcome = "Cancelled" });
        var second = await _api.PostAsync();

        var list = (await _api.Http.GetFromJsonAsync<JsonElement>("requests", Cancel)).EnumerateArray().ToList();

        Assert.Equal([second, first], list.Select(r => r.GetProperty("id").GetString()));
        Assert.Equal(["Failure", "Pending"], list.Select(r => r.GetProperty("status").GetString()));
        Assert.EndsWith("Z", list[0].GetProperty("createdAt").GetString());
    }

    [Fact]
    public async Task Journal_keeps_calls_and_answers()
    {
        var id = await _api.PostAsync();
        await _api.Client.GetSignResponseAsync(id, "en");
        await Assert.ThrowsAnyAsync<FaultException>(() => _api.Client.GetSignResponseAsync(new string('0', 32), "en"));

        var all = (await _api.Http.GetFromJsonAsync<JsonElement>("journal", Cancel)).EnumerateArray().ToList();
        var own = (await _api.Http.GetFromJsonAsync<JsonElement>($"journal?requestId={id}", Cancel)).EnumerateArray().ToList();

        Assert.Equal(["GetSignResponse", "GetSignResponse", "PostSignRequest"], all.Select(e => Text(e, "operation")));
        Assert.Equal(500, all[0].GetProperty("httpStatus").GetInt32());
        Assert.Contains("RequestNotFound", Text(all[0], "soapOut"));
        Assert.Equal(["GetSignResponse", "PostSignRequest"], own.Select(e => Text(e, "operation")));
        Assert.All(own, e => Assert.Equal("demo-system", Text(e, "clientSystem")));
        Assert.Contains("ShortContentDescription", Text(own[1], "soapIn"));
        Assert.Contains(id, Text(own[1], "soapOut"));

        static string Text(JsonElement entry, string name) => entry.GetProperty(name).GetString()!;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 2)]
    public async Task Journal_size_is_limited(int size, int expected)
    {
        await using var emulator = new EmulatorFixture { ExtraArguments = [$"--Emulator:JournalSize={size}"] };
        await emulator.InitializeAsync();
        var client = emulator.CreateClient();
        for (var i = 0; i < 3; i++) await client.PostSignRequestAsync(SoapContractTests.HashRequest());
        using var http = emulator.CreateHttpClient();

        var entries = await http.GetFromJsonAsync<JsonElement>("/_emulator/journal", Cancel);

        Assert.Equal(expected, entries.GetArrayLength());
    }
}
