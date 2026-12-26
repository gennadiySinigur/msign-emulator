using Egov.Integrations.MSign.Soap;
using Microsoft.Data.Sqlite;

namespace MSignEmulator.Tests;

public sealed class RequestStorageTests
{
    [Fact]
    public async Task Request_survives_a_restart()
    {
        await using var emulator = await StartAsync();
        var id = await emulator.CreateClient().PostSignRequestAsync(SoapContractTests.HashRequest());

        await emulator.RestartAsync();

        Assert.Equal(SignStatus.Pending, (await emulator.CreateClient().GetSignResponseAsync(id, "ro")).Status);
    }

    [Fact]
    public async Task Database_of_another_version_is_recreated()
    {
        await using var emulator = await StartAsync();
        var id = await emulator.CreateClient().PostSignRequestAsync(SoapContractTests.HashRequest());

        await emulator.RestartAsync(whileStopped: () =>
        {
            using var connection = new SqliteConnection($"Data Source={emulator.DatabasePath};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999";
            command.ExecuteNonQuery();
        });

        var client = emulator.CreateClient();
        var fault = await Assert.ThrowsAnyAsync<System.ServiceModel.FaultException>(
            () => client.GetSignResponseAsync(id, "ro"));
        Assert.Equal("RequestNotFound", fault.Code.Name);
        Assert.NotEmpty(await client.PostSignRequestAsync(SoapContractTests.HashRequest()));
    }

    [Fact]
    public async Task Request_expires_when_its_time_is_over()
    {
        await using var emulator = await StartAsync("--Emulator:RequestLifetimeMinutes=0");
        var client = emulator.CreateClient();
        var id = await client.PostSignRequestAsync(SoapContractTests.HashRequest());

        var response = await client.GetSignResponseAsync(id, "en");

        Assert.Equal(SignStatus.Expired, response.Status);
        Assert.Equal("The sign request has expired.", response.Message);
    }

    private static async Task<EmulatorFixture> StartAsync(params string[] arguments)
    {
        var emulator = new EmulatorFixture { ExtraArguments = arguments };
        await emulator.InitializeAsync();
        return emulator;
    }
}
