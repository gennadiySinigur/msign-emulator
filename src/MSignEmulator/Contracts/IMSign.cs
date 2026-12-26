using CoreWCF;

namespace MSignEmulator.Contracts;

/// <summary>
/// The MSign SOAP contract, written from the public API reference:
/// https://github.com/egov-moldova/egov4dev/blob/main/docs/guides/msign/api-reference.en.md
/// </summary>
[ServiceContract(Name = "IMSign", Namespace = Xml.Namespace)]
public interface IMSign
{
    [OperationContract]
    Task<string> PostSignRequest(SignRequest request);

    [OperationContract]
    Task<SignResponse> GetSignResponse(string requestID, string? language);

    [OperationContract]
    Task<VerificationResponse> VerifySignatures(VerificationRequest request);
}

internal static class Xml
{
    public const string Namespace = "https://msign.gov.md";
}
