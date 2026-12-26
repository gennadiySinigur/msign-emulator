using System.Net;
using System.ServiceModel;
using Egov.Integrations.MSign.Soap;
using MSignEmulator.Testcontainers;

namespace MSignEmulator.Tests;

/// <summary>Tests the Docker image through the Testcontainers module, as an application would.</summary>
public sealed class ContainerTests : IAsyncLifetime
{
    private static readonly string? Image = Environment.GetEnvironmentVariable("MSIGN_EMULATOR_IMAGE");

    private MSignEmulatorContainer? _container;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (Image is null) return;
        _container = new MSignEmulatorBuilder(Image).WithSetting("PdfProfile", "PadesT").Build();
        await _container.StartAsync(Cancel);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null) await _container.DisposeAsync();
    }

    [Fact]
    public async Task Application_tests_success_refusal_and_expiry_without_a_browser()
    {
        Assert.SkipWhen(Image is null, "Set MSIGN_EMULATOR_IMAGE to the name of a built image.");
        var emulator = _container!;
        var client = EmulatorFixture.CreateClient(emulator.ApiAddress, emulator.FrontendAddress,
            await emulator.GetClientCertificateAsync(Cancel), await emulator.GetCaCertificateAsync(Cancel));

        // On command
        var id = await client.PostSignRequestAsync(PdfRequest());
        Assert.Equal(SignStatus.Pending, (await client.GetSignResponseAsync(id, "en")).Status);
        await emulator.CompleteAsync(id, SigningOutcome.Success, "2000000000002", Cancel);
        var signed = await client.GetSignResponseAsync(id, "en");
        Assert.Equal(SignStatus.Success, signed.Status);
        var verified = await client.VerifySignaturesAsync(new VerificationRequest
        {
            SignedContentType = ContentType.Pdf,
            Contents = [new VerificationContent { Signature = signed.Results.Single().Signature }],
        });
        Assert.True(verified.Results.Single().SignaturesValid);
        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => emulator.CompleteAsync(id, SigningOutcome.Expired, cancellationToken: Cancel));
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);

        // By scenarios
        await emulator.AddScenarioAsync(new SigningScenario { Outcome = SigningOutcome.Cancelled, Uses = 1 }, Cancel);
        await emulator.AddScenarioAsync(new SigningScenario { Outcome = SigningOutcome.Expired, Uses = 1 }, Cancel);
        await emulator.AddScenarioAsync(new SigningScenario { Fault = SoapFault.AuthorizationFailed }, Cancel);
        Assert.Equal(SignStatus.Failure, await StatusOfNewRequestAsync());
        Assert.Equal(SignStatus.Expired, await StatusOfNewRequestAsync());
        await Assert.ThrowsAnyAsync<FaultException>(StatusOfNewRequestAsync);
        await emulator.ClearScenariosAsync(Cancel);
        Assert.Equal(SignStatus.Pending, await StatusOfNewRequestAsync());

        async Task<SignStatus> StatusOfNewRequestAsync() =>
            (await client.GetSignResponseAsync(await client.PostSignRequestAsync(PdfRequest()), "en")).Status;
    }

    private static SignRequest PdfRequest()
    {
        var request = SoapContractTests.HashRequest();
        request.ContentType = ContentType.Pdf;
        request.Contents[0].Content = TestPdf.Create();
        return request;
    }
}
