using CoreWCF;
using MSignEmulator.Contracts;
using MSignEmulator.Signing;

namespace MSignEmulator;

[ServiceBehavior(Name = "MSign", Namespace = Xml.Namespace)]
public sealed class MSignService(
    IHttpContextAccessor http, ClientSystems systems, SignRequestStore store,
    XadesSignatures xades, PdfSignatures pdf, ILogger<MSignService> logger) : IMSign
{
    public async Task<string> PostSignRequest(SignRequest request)
    {
        var system = Authenticate("Unknown service consumer");
        RequestValidator.Validate(request);
        if (request.ContentType == ContentType.Pdf)
        {
            foreach (var content in request.Contents!)
                if (!await pdf.CanSignAsync(content.Content!))
                    throw MSignFault.InvalidParameter("Content must be a readable PDF file without encryption");
        }

        if (request.ContentType == ContentType.Hash && request.Contents!.Any(c => c.Content!.Length == 20))
            logger.LogWarning("{System} sent a SHA-1 hash. The MSign provider specification no longer accepts SHA-1.", system.Name);

        var id = await store.AddAsync(system, request);
        logger.LogInformation("{System} posted sign request {RequestId}: {Count} x {ContentType}",
            system.Name, id, request.Contents!.Length, request.ContentType);
        return id;
    }

    public async Task<SignResponse> GetSignResponse(string requestID, string? language)
    {
        var system = Authenticate("Unknown or unregistered system");
        var lang = RequestValidator.Language(language);
        if (string.IsNullOrWhiteSpace(requestID)) throw MSignFault.InvalidParameter("requestID is required");

        var stored = await store.FindAsync(requestID) ?? throw MSignFault.RequestNotFound();
        if (stored.ClientCertificateSerial != system.CertificateSerial)
            throw MSignFault.AuthorizationFailed("This signature request was not initiated by this system");
        
        return new SignResponse
        {
            Status = stored.Status,
            Message = Texts.For(lang).Outcome(stored),
            Results = stored.Status == SignStatus.Success ? await store.GetResultsAsync(stored.Id) : null,
        };
    }

    public async Task<VerificationResponse> VerifySignatures(VerificationRequest request)
    {
        Authenticate("Unknown service consumer");
        RequestValidator.Validate(request);

        var texts = Texts.For(RequestValidator.Language(request.Language));
        var results = new List<VerificationResult>();
        foreach (var content in request.Contents!)
        {
            var signatures = request.SignedContentType == ContentType.Pdf
                ? await pdf.VerifyAsync(content.Signature!)
                : xades.Verify(content.Signature!, content.Content!);
            results.Add(new VerificationResult
            {
                CorrelationID = content.CorrelationID,
                SignaturesValid = signatures.Count > 0 && signatures.All(s => s.Validity == Validity.Valid),
                Message = texts.Verification(signatures),
                Certificates = signatures.All(s => s.Certificate is null) ? null :
                [
                    .. signatures.Where(s => s.Certificate is not null).Select(s => new VerificationCertificate
                    {
                        Certificate = s.Certificate!.RawData,
                        SignatureValid = s.Validity == Validity.Valid,
                        SignedAt = s.SignedAt?.UtcDateTime,
                        Subject = s.Certificate.Subject,
                    }),
                ],
            });
        }
        return new VerificationResponse { Results = [.. results] };
    }

    private ClientSystem Authenticate(string unknownMessage)
    {
        var certificate = http.HttpContext?.Connection.ClientCertificate
            ?? throw MSignFault.AuthenticationFailed("Invalid authentication certificate provided");
        return systems.Find(certificate)
            ?? throw MSignFault.AuthenticationFailed($"{unknownMessage}: {certificate.SerialNumber}");
    }
}
