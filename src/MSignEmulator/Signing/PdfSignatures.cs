using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using MSignEmulator.Certificates;
using SimpleSign.PAdES.Inspection;
using SimpleSign.PAdES.Signing;

namespace MSignEmulator.Signing;

public enum PdfProfile
{
    /// <summary>adbe.pkcs7.detached with a timestamp and an embedded revocation list, as mobile signatures have.</summary>
    Mobile,

    /// <summary>PAdES baseline T, as the MSign specification for signature providers requires.</summary>
    PadesT,
}

/// <summary>
/// Signs PDF files and verifies them. SimpleSign finds and reserves the place for a signature in the file;
/// the signature itself is built here, because the library does not produce the Mobile profile.
/// </summary>
public sealed class PdfSignatures(
    CertificateFiles certificates, TimestampAuthority timestamps, EmulatorOptions options, TimeProvider time)
{
    private const string TimestampAttribute = "1.2.840.113549.1.9.16.2.14";
    private const string RevocationAttribute = "1.2.840.113583.1.1.8";
    private static readonly Oid Sha256 = new("2.16.840.1.101.3.4.2.1");

    public async Task<bool> CanSignAsync(byte[] pdf)
    {
        try
        {
            await PrepareAsync(pdf, null, time.GetUtcNow());
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false; // the library reports damaged files with exceptions of many types
        }
    }

    public async Task<byte[]> SignAsync(byte[] pdf, X509Certificate2 signer, string? reason)
    {
        var signingTime = time.GetUtcNow().AddMinutes(options.SigningTimeOffsetMinutes);
        var (output, place) = await PrepareAsync(pdf, reason, signingTime);
        using (output)
        {
            var bytes = output.GetBuffer().AsSpan(0, (int)output.Length);
            byte[] signed =
            [
                .. bytes.Slice((int)place.ByteRange.Offset1, (int)place.ByteRange.Length1),
                .. bytes.Slice((int)place.ByteRange.Offset2, (int)place.ByteRange.Length2),
            ];
            await PdfSignatureWriter.FinalizeAsync(output, place, CreateCms(signed, signer, signingTime));
            return output.ToArray();
        }
    }

    /// <summary>Checks every signature in the file. The list is empty when there are none.</summary>
    public async Task<IReadOnlyList<VerifiedSignature>> VerifyAsync(byte[] pdf)
    {
        IReadOnlyList<PadesSignatureData> signatures;
        try
        {
            signatures = await PadesExtractor.ExtractAsync(pdf);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return [new VerifiedSignature(Validity.Invalid)];
        }

        // Each signature covers the file as it was at that moment, so the longest one must reach the end:
        // anything after it was added without a signature.
        var last = signatures.Count == 0 ? 0 : signatures.Max(s => s.ByteRange.Offset2 + s.ByteRange.Length2);
        return [.. signatures.Select(s => Verify(pdf, s, last == pdf.Length))];
    }

    private async Task<(MemoryStream Output, PdfSignaturePrepareResult Place)> PrepareAsync(
        byte[] pdf, string? reason, DateTimeOffset signingTime)
    {
        var mobile = options.PdfProfile == PdfProfile.Mobile;
        using var input = new MemoryStream(pdf, writable: false);
        var output = new MemoryStream();
        var place = await PdfSignatureWriter.PrepareAsync(input, output, new SignatureFieldOptions
        {
            Reason = reason,
            SubFilter = mobile ? PdfSignatureSubFilter.AdbePkcs7Detached : PdfSignatureSubFilter.EtsiCadesDetached,
            ContentsReservedBytes =
                PdfSignatureWriter.DefaultContentsReservedBytes + (mobile ? certificates.RevocationList.Length : 0),
        }, signingTime: signingTime);
        return (output, place);
    }

    private byte[] CreateCms(byte[] signed, X509Certificate2 certificate, DateTimeOffset signingTime)
    {
        var signer = new CmsSigner(certificate)
        {
            DigestAlgorithm = Sha256,
            IncludeOption = X509IncludeOption.EndCertOnly,
            Certificates = { certificates.Ca },
        };
        if (options.PdfProfile == PdfProfile.Mobile)
        {
            signer.SignedAttributes.Add(new Pkcs9SigningTime(signingTime.UtcDateTime));
            signer.SignedAttributes.Add(RevocationInfo());
        }
        else
        {
            // PAdES forbids the signing-time attribute: the time is in the PDF signature dictionary.
            signer.SignedAttributes.Add(TimestampAuthority.SigningCertificate(certificate));
        }

        var cms = new SignedCms(new ContentInfo(signed), detached: true);
        cms.ComputeSignature(signer);
        var info = cms.SignerInfos[0];
        info.AddUnsignedAttribute(new AsnEncodedData(TimestampAttribute, timestamps.Stamp(info.GetSignature())));
        return cms.Encode();
    }

    /// <summary>Adobe's RevocationInfoArchival with one revocation list.</summary>
    private AsnEncodedData RevocationInfo()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        using (writer.PushSequence())
            writer.WriteEncodedValue(certificates.RevocationList);
        return new AsnEncodedData(RevocationAttribute, writer.Encode());
    }

    private VerifiedSignature Verify(byte[] pdf, PadesSignatureData data, bool coversFile)
    {
        X509Certificate2? certificate = null;
        try
        {
            var cms = new SignedCms(new ContentInfo(data.SignedData), detached: true);
            cms.Decode(data.CmsSignature);
            var signer = cms.SignerInfos.Count == 1 ? cms.SignerInfos[0] : null;
            certificate = signer?.Certificate;
            if (certificate is null || !coversFile || !SkipsOnlyTheSignature(pdf, data))
                return new VerifiedSignature(Validity.Invalid, certificate);
            signer!.CheckSignature(verifySignatureOnly: true);

            DateTimeOffset? signedAt = null;
            var attribute = signer.UnsignedAttributes.Cast<CryptographicAttributeObject>()
                .FirstOrDefault(a => a.Oid.Value == TimestampAttribute);
            if (attribute is not null)
            {
                if (!Rfc3161TimestampToken.TryDecode(attribute.Values[0].RawData, out var token, out _)
                    || !token.VerifySignatureForSignerInfo(signer, out var authority))
                    return new VerifiedSignature(Validity.Invalid, certificate);
                if (timestamps.IsIssuedHere(authority, token.TokenInfo.Timestamp)) signedAt = token.TokenInfo.Timestamp;
            }

            var trusted = certificates.IsIssuedHere(certificate, signedAt ?? time.GetUtcNow());
            return new VerifiedSignature(trusted ? Validity.Valid : Validity.Untrusted, certificate, signedAt);
        }
        catch (CryptographicException)
        {
            return new VerifiedSignature(Validity.Invalid, certificate);
        }
    }

    /// <summary>
    /// The bytes that ByteRange leaves out must be the hexadecimal signature and nothing else,
    /// otherwise content could hide there.
    /// </summary>
    private static bool SkipsOnlyTheSignature(byte[] pdf, PadesSignatureData data)
    {
        var range = data.ByteRange;
        if (!range.IsValid || range.Offset1 != 0 || range.Offset2 > pdf.Length) return false;
        var skipped = pdf.AsSpan((int)range.Length1, (int)(range.Offset2 - range.Length1));
        return skipped.Length > 2 && skipped[0] == '<' && skipped[^1] == '>'
            && !skipped[1..^1].ContainsAnyExcept("0123456789abcdefABCDEF"u8);
    }
}
