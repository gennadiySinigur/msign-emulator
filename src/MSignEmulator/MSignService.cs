using CoreWCF;
using MSignEmulator.Contracts;
using MSignEmulator.Signing;

namespace MSignEmulator;

[ServiceBehavior(Name = "MSign", Namespace = Xml.Namespace)]
public sealed class MSignService(
    IHttpContextAccessor http, ClientSystems systems, SignRequestStore store, ILogger<MSignService> logger) : IMSign
{
    public string PostSignRequest(SignRequest request)
    {
        var system = Authenticate("Unknown service consumer");
        RequestValidator.Validate(request);

        if (request.ContentType == ContentType.Hash && request.Contents!.Any(c => c.Content!.Length == 20))
            logger.LogWarning("{System} sent a SHA-1 hash. The MSign provider specification no longer accepts SHA-1.", system.Name);

        var stored = store.Add(system, request);
        logger.LogInformation("{System} posted sign request {RequestId}: {Count} x {ContentType}",
            system.Name, stored.Id, request.Contents!.Length, request.ContentType);
        return stored.Id;
    }

    public SignResponse GetSignResponse(string requestID, string? language)
    {
        var system = Authenticate("Unknown or unregistered system");
        RequestValidator.Language(language);
        if (string.IsNullOrWhiteSpace(requestID)) throw MSignFault.InvalidParameter("requestID is required");

        var stored = store.Find(requestID) ?? throw MSignFault.RequestNotFound();
        if (stored.Owner != system)
            throw MSignFault.AuthorizationFailed("This signature request was not initiated by this system");
        return new SignResponse { Status = stored.Status };
    }

    public VerificationResponse VerifySignatures(VerificationRequest request)
    {
        Authenticate("Unknown service consumer");
        RequestValidator.Validate(request);

        // Until real verification exists, nothing may be reported as valid.
        return new VerificationResponse
        {
            Results = [.. request.Contents!.Select(c => new VerificationResult
            {
                CorrelationID = c.CorrelationID,
                SignaturesValid = false,
                Message = "msign-emulator cannot verify signatures yet",
            })],
        };
    }

    private ClientSystem Authenticate(string unknownMessage)
    {
        var certificate = http.HttpContext?.Connection.ClientCertificate
            ?? throw MSignFault.AuthenticationFailed("Invalid authentication certificate provided");
        return systems.Find(certificate)
            ?? throw MSignFault.AuthenticationFailed($"{unknownMessage}: {certificate.SerialNumber}");
    }
}
