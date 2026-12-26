using MSignEmulator.Certificates;
using MSignEmulator.Contracts;

namespace MSignEmulator.Signing;

/// <summary>
/// Stands in for real signing until it exists. The certificate is a real test certificate of the signer,
/// but the "signature" is an XML marker for a hash and the unchanged document for a PDF.
/// </summary>
public sealed class SignatureStub(CertificateFiles certificates)
{
    public byte[] IssueCertificate(Person signer) => certificates.IssueSigner(signer).RawData;

    public byte[] Sign(ContentType type, byte[] content) => type == ContentType.Pdf
        ? content
        : System.Text.Encoding.UTF8.GetBytes(
            $"<StubSignature xmlns=\"urn:msign-emulator\">{Convert.ToBase64String(content)}</StubSignature>");
}
