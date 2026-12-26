using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using MSignEmulator.Certificates;

namespace MSignEmulator.Signing;

/// <summary>Issues RFC 3161 timestamps inside the process, so that signing works without internet access.</summary>
public sealed class TimestampAuthority(CertificateFiles certificates, TimeProvider time)
{
    private const string TimestampInfoType = "1.2.840.113549.1.9.16.1.4";
    private static readonly Oid Sha256 = new("2.16.840.1.101.3.4.2.1");

    // An arbitrary identifier in the UUID arc: the policy exists only in this emulator.
    private static readonly Oid Policy = new("2.25.113602960504958845841787486753920746305");

    /// <summary>Returns a DER-encoded timestamp token for the data.</summary>
    public byte[] Stamp(ReadOnlySpan<byte> data)
    {
        var info = new Rfc3161TimestampTokenInfo(
            Policy, Sha256, SHA256.HashData(data), CertificateFiles.CreateSerial(), time.GetUtcNow());
        var cms = new SignedCms(new ContentInfo(new Oid(TimestampInfoType), info.Encode()));
        cms.ComputeSignature(new CmsSigner(certificates.Timestamping)
        {
            DigestAlgorithm = Sha256,
            IncludeOption = X509IncludeOption.EndCertOnly,
            SignedAttributes = { SigningCertificate(certificates.Timestamping) },
        });
        return cms.Encode();
    }

    /// <summary>Accepts a timestamp only from this authority. Whether it matches the data is for the caller to check.</summary>
    public bool IsIssuedHere([NotNullWhen(true)] X509Certificate2? timestampSigner, DateTimeOffset at) =>
        timestampSigner is not null && certificates.IsIssuedHere(timestampSigner, at);

    /// <summary>The ESS signing-certificate-v2 attribute: binds a signature to its certificate.</summary>
    public static AsnEncodedData SigningCertificate(X509Certificate2 certificate)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())        // SigningCertificateV2
        using (writer.PushSequence())        // certs
        using (writer.PushSequence())        // ESSCertIDv2, SHA-256 by default
            writer.WriteOctetString(SHA256.HashData(certificate.RawData));
        return new AsnEncodedData("1.2.840.113549.1.9.16.2.47", writer.Encode());
    }
}
