using System.Net;
using System.Security.Cryptography;
using System.ServiceModel;
using System.Text;
using System.Xml.Linq;
using Egov.Integrations.MSign.Soap;

namespace MSignEmulator.Tests;

public sealed class SoapContractTests(EmulatorFixture emulator)
{
    private static readonly byte[] Pdf = TestPdf.Create();

    [Fact]
    public async Task Posted_request_is_pending()
    {
        var client = emulator.CreateClient();
        var id = await client.PostSignRequestAsync(HashRequest());

        var response = await client.GetSignResponseAsync(id, "ru");

        Assert.Equal(SignStatus.Pending, response.Status);
        Assert.Null(response.Results);
    }

    [Fact]
    public async Task Request_with_every_field_is_accepted()
    {
        var id = await emulator.CreateClient().PostSignRequestAsync(new SignRequest
        {
            ContentType = ContentType.Pdf,
            ShortContentDescription = "Contract",
            ContentDescription = "Long description",
            SignatureReason = "Approval",
            ExpectedSigner = new ExpectedSigner
            {
                ID = "2000000000001",
                DelegatorType = DelegatorType.Organization,
                DelegatorID = "1000000000001",
                DelegatedRoleID = 7,
            },
            Contents =
            [
                new SignContent { Content = Pdf, CorrelationID = "a", Name = "a.pdf", MultipleSignatures = true },
                new SignContent { Content = Pdf, CorrelationID = "b", Name = "b.pdf" },
            ],
        });

        Assert.NotEmpty(id);
    }

    [Fact]
    public async Task File_of_15_megabytes_is_accepted()
    {
        var request = HashRequest();
        request.ContentType = ContentType.Pdf;
        request.Contents[0].Content = TestPdf.Create(15 * 1024 * 1024 - 1024);

        Assert.NotEmpty(await emulator.CreateClient().PostSignRequestAsync(request));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(64)]
    public async Task Known_hash_lengths_are_accepted(int length)
    {
        var request = HashRequest();
        request.Contents[0].Content = RandomNumberGenerator.GetBytes(length);

        Assert.NotEmpty(await emulator.CreateClient().PostSignRequestAsync(request));
    }

    public static TheoryData<string, Action<SignRequest>> InvalidRequests => new()
    {
        { "ShortContentDescription is required", r => r.ShortContentDescription = null },
        { "ShortContentDescription must not be longer than 90 characters", r => r.ShortContentDescription = new('x', 91) },
        { "ContentDescription must not be longer than 512 characters", r => r.ContentDescription = new('x', 513) },
        { "Contents must have at least one element", r => r.Contents = [] },
        { "Content is required", r => r.Contents[0].Content = null },
        { "Content must be a hash of 20, 32, 48 or 64 bytes", r => r.Contents[0].Content = new byte[21] },
        { "Content must be a PDF file", r => r.ContentType = ContentType.Pdf },
        {
            "Content must be a readable PDF file without encryption",
            r => { r.ContentType = ContentType.Pdf; r.Contents[0].Content = "%PDF-1.7\n%%EOF"u8.ToArray(); }
        },
        { "CorrelationID must be unique within a request", r => r.Contents = [r.Contents[0], r.Contents[0]] },
        { "ExpectedSigner.ID must contain 13 digits", r => r.ExpectedSigner = new ExpectedSigner { ID = "123" } },
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_request_returns_InvalidParameter(string message, Action<SignRequest> spoil)
    {
        var request = HashRequest();
        spoil(request);

        var fault = await Fault(() => emulator.CreateClient().PostSignRequestAsync(request));

        Assert.Equal("InvalidParameter", fault.Code.Name);
        Assert.Equal(message, fault.Message);
    }

    [Fact]
    public async Task Unknown_language_returns_InvalidParameter()
    {
        var client = emulator.CreateClient();
        var id = await client.PostSignRequestAsync(HashRequest());

        Assert.Equal("InvalidParameter", (await Fault(() => client.GetSignResponseAsync(id, "de"))).Code.Name);
    }

    [Fact]
    public async Task Unknown_request_returns_RequestNotFound() =>
        Assert.Equal("RequestNotFound",
            (await Fault(() => emulator.CreateClient().GetSignResponseAsync("missing", "ro"))).Code.Name);

    [Fact]
    public async Task Request_of_another_system_returns_AuthorizationFailed()
    {
        var id = await emulator.CreateClient().PostSignRequestAsync(HashRequest());
        var other = emulator.CreateClient(emulator.OtherSystem);

        Assert.Equal("AuthorizationFailed", (await Fault(() => other.GetSignResponseAsync(id, "ro"))).Code.Name);
    }

    [Fact]
    public async Task Unregistered_certificate_returns_AuthenticationFailed()
    {
        var client = emulator.CreateClient(emulator.UnknownSystem);

        var fault = await Fault(() => client.PostSignRequestAsync(HashRequest()));

        Assert.Equal("AuthenticationFailed", fault.Code.Name);
        Assert.Contains(emulator.UnknownSystem.SerialNumber, fault.Message);
    }

    [Fact]
    public async Task Missing_certificate_returns_AuthenticationFailed_fault()
    {
        const string body = """
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body>
              <GetSignResponse xmlns="https://msign.gov.md"><requestID>x</requestID></GetSignResponse>
            </s:Body></s:Envelope>
            """;
        using var http = emulator.CreateHttpClient();
        using var content = new StringContent(body, Encoding.UTF8, "text/xml");
        content.Headers.Add("SOAPAction", "\"https://msign.gov.md/IMSign/GetSignResponse\"");

        using var response = await http.PostAsync("MSign.svc", content, TestContext.Current.CancellationToken);
        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.EndsWith("AuthenticationFailed", xml.Descendants("faultcode").Single().Value);
    }

    [Fact]
    public async Task Unsigned_and_unreadable_documents_are_reported_as_not_valid()
    {
        var response = await emulator.CreateClient().VerifySignaturesAsync(new VerificationRequest
        {
            SignedContentType = ContentType.Pdf,
            Language = "en",
            Contents =
            [
                new VerificationContent { CorrelationID = "unsigned", Signature = Pdf },
                new VerificationContent { CorrelationID = "garbage", Signature = [1, 2, 3] },
            ],
        });

        Assert.Equal(["unsigned", "garbage"], response.Results.Select(r => r.CorrelationID));
        Assert.All(response.Results, r => Assert.False(r.SignaturesValid));
        Assert.Equal(
            ["The document has no signatures", "The signature is not valid"], response.Results.Select(r => r.Message));
    }

    [Fact]
    public async Task Wsdl_describes_all_operations_at_the_requested_address()
    {
        using var http = emulator.CreateHttpClient();
        var wsdl = XDocument.Parse(await http.GetStringAsync("MSign.svc?singleWsdl", TestContext.Current.CancellationToken));
        XNamespace ns = "http://schemas.xmlsoap.org/wsdl/";
        XNamespace soap = "http://schemas.xmlsoap.org/wsdl/soap/";

        Assert.Equal(
            ["GetSignResponse", "PostSignRequest", "VerifySignatures"],
            wsdl.Descendants(ns + "portType").Elements(ns + "operation").Select(o => (string)o.Attribute("name")!).Order());
        Assert.Equal(
            new Uri(emulator.Address, "MSign.svc").ToString(),
            (string)wsdl.Descendants(soap + "address").Single().Attribute("location")!);
    }

    internal static SignRequest HashRequest() => new()
    {
        ContentType = ContentType.Hash,
        ShortContentDescription = "Test",
        Contents = [new SignContent { Content = SHA256.HashData("test"u8), CorrelationID = "a" }],
    };

    private static async Task<FaultException> Fault(Func<Task> call) =>
        await Assert.ThrowsAnyAsync<FaultException>(call);
}
