using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;
using MSignEmulator.Certificates;

namespace MSignEmulator.Signing;

/// <summary>
/// Signs a hash with a detached XAdES baseline T signature and verifies it. The XML is built by hand:
/// SignedXml computes the digest of a document itself and cannot take a ready one.
/// </summary>
/// <remarks>
/// MSign does not publish the exact XML. The emulator puts the hash into the DigestValue of a reference to
/// the document, which is what "detached XAdES over that hash" means in the MSign specification for providers.
/// </remarks>
public sealed class XadesSignatures(
    CertificateFiles certificates, TimestampAuthority timestamps, EmulatorOptions options, TimeProvider time)
{
    private const string Canonicalization = "http://www.w3.org/2001/10/xml-exc-c14n#";
    private const string RsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    private const string Sha256 = "http://www.w3.org/2001/04/xmlenc#sha256";
    private const string SignedPropertiesType = "http://uri.etsi.org/01903#SignedProperties";

    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";
    private static readonly XNamespace Xades = "http://uri.etsi.org/01903/v1.3.2#";

    private static readonly XmlNamespaceManager Prefixes = CreatePrefixes();

    // MSign receives only the bytes of a hash, so its algorithm is known by its length.
    private static string? DigestAlgorithm(int length) => length switch
    {
        20 => "http://www.w3.org/2000/09/xmldsig#sha1",
        32 => Sha256,
        48 => "http://www.w3.org/2001/04/xmldsig-more#sha384",
        64 => "http://www.w3.org/2001/04/xmlenc#sha512",
        _ => null,
    };

    public byte[] Sign(byte[] hash, string? documentName, X509Certificate2 signer)
    {
        var id = "id-" + Guid.NewGuid().ToString("N");
        var signingTime = time.GetUtcNow().AddMinutes(options.SigningTimeOffsetMinutes);
        var xml = Load(new XElement(Ds + "Signature",
            new XAttribute(XNamespace.Xmlns + "ds", Ds), new XAttribute("Id", id),
            new XElement(Ds + "SignedInfo",
                Method("CanonicalizationMethod", Canonicalization),
                Method("SignatureMethod", RsaSha256),
                new XElement(Ds + "Reference",
                    new XAttribute("Id", id + "-document"),
                    new XAttribute("URI", Uri.EscapeDataString(documentName ?? "document")),
                    Method("DigestMethod", DigestAlgorithm(hash.Length)!),
                    new XElement(Ds + "DigestValue", Convert.ToBase64String(hash))),
                new XElement(Ds + "Reference",
                    new XAttribute("Type", SignedPropertiesType), new XAttribute("URI", $"#{id}-properties"),
                    new XElement(Ds + "Transforms", Method("Transform", Canonicalization)),
                    Method("DigestMethod", Sha256),
                    new XElement(Ds + "DigestValue"))),
            new XElement(Ds + "SignatureValue", new XAttribute("Id", id + "-value")),
            new XElement(Ds + "KeyInfo", new XElement(Ds + "X509Data",
                new XElement(Ds + "X509Certificate", Convert.ToBase64String(signer.RawData)),
                new XElement(Ds + "X509Certificate", Convert.ToBase64String(certificates.Ca.RawData)))),
            new XElement(Ds + "Object", new XElement(Xades + "QualifyingProperties",
                new XAttribute(XNamespace.Xmlns + "xades", Xades), new XAttribute("Target", "#" + id),
                new XElement(Xades + "SignedProperties", new XAttribute("Id", id + "-properties"),
                    new XElement(Xades + "SignedSignatureProperties",
                        new XElement(Xades + "SigningTime", signingTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
                        new XElement(Xades + "SigningCertificateV2", new XElement(Xades + "Cert",
                            new XElement(Xades + "CertDigest",
                                Method("DigestMethod", Sha256),
                                new XElement(Ds + "DigestValue",
                                    Convert.ToBase64String(SHA256.HashData(signer.RawData))))))),
                    new XElement(Xades + "SignedDataObjectProperties",
                        new XElement(Xades + "DataObjectFormat",
                            new XAttribute("ObjectReference", $"#{id}-document"),
                            new XElement(Xades + "MimeType", "application/octet-stream")))),
                new XElement(Xades + "UnsignedProperties", new XElement(Xades + "UnsignedSignatureProperties",
                    new XElement(Xades + "SignatureTimeStamp",
                        Method("CanonicalizationMethod", Canonicalization),
                        new XElement(Xades + "EncapsulatedTimeStamp"))))))).ToString(SaveOptions.DisableFormatting));

        // From the inside out: the properties, the signature over them, the timestamp over the signature.
        Find(xml, Paths.PropertiesDigest).InnerText =
            Convert.ToBase64String(SHA256.HashData(Canonicalize(Find(xml, Paths.Properties))));
        using (var key = signer.GetRSAPrivateKey()!)
        {
            Find(xml, Paths.Value).InnerText = Convert.ToBase64String(key.SignData(
                Canonicalize(Find(xml, Paths.SignedInfo)), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        Find(xml, Paths.Timestamp).InnerText =
            Convert.ToBase64String(timestamps.Stamp(Canonicalize(Find(xml, Paths.Value))));

        return System.Text.Encoding.UTF8.GetBytes(xml.OuterXml);
    }

    public IReadOnlyList<VerifiedSignature> Verify(byte[] signature, byte[] hash)
    {
        X509Certificate2? certificate = null;
        try
        {
            using var stream = new MemoryStream(signature, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            xml.Load(reader);

            certificate = X509CertificateLoader.LoadCertificate(Bytes(xml, Paths.Certificate));
            return [Verify(xml, certificate, hash)];
        }
        catch (Exception e) when (e is XmlException or FormatException or CryptographicException)
        {
            return [new VerifiedSignature(Validity.Invalid, certificate)];
        }
    }

    // Every part is taken by its exact place, never by its Id, so a signed part cannot be swapped for another one.
    private VerifiedSignature Verify(XmlDocument xml, X509Certificate2 certificate, byte[] hash)
    {
        using var key = certificate.GetRSAPublicKey();
        var intact =
            Algorithm(xml, "ds:CanonicalizationMethod") == Canonicalization
            && Algorithm(xml, "ds:SignatureMethod") == RsaSha256
            && xml.SelectNodes($"{Paths.SignedInfo}/ds:Reference", Prefixes)!.Count == 2
            // the document
            && Algorithm(xml, "ds:Reference[1]/ds:DigestMethod") == DigestAlgorithm(hash.Length)
            && Bytes(xml, Paths.DocumentDigest).AsSpan().SequenceEqual(hash)
            // the properties
            && Find(xml, $"{Paths.SignedInfo}/ds:Reference[2]").GetAttribute("Type") == SignedPropertiesType
            && Find(xml, $"{Paths.SignedInfo}/ds:Reference[2]").GetAttribute("URI")
                == "#" + Find(xml, Paths.Properties).GetAttribute("Id")
            && Algorithm(xml, "ds:Reference[2]/ds:DigestMethod") == Sha256
            && Bytes(xml, Paths.PropertiesDigest).AsSpan()
                .SequenceEqual(SHA256.HashData(Canonicalize(Find(xml, Paths.Properties))))
            && Bytes(xml, Paths.CertificateDigest).AsSpan().SequenceEqual(SHA256.HashData(certificate.RawData))
            // the signature
            && key is not null
            && key.VerifyData(Canonicalize(Find(xml, Paths.SignedInfo)), Bytes(xml, Paths.Value),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (!intact) return new VerifiedSignature(Validity.Invalid, certificate);

        DateTimeOffset? signedAt = null;
        if (xml.SelectSingleNode(Paths.Timestamp, Prefixes) is not null)
        {
            if (!Rfc3161TimestampToken.TryDecode(Bytes(xml, Paths.Timestamp), out var token, out _)
                || !token.VerifySignatureForData(Canonicalize(Find(xml, Paths.Value)), out var authority))
                return new VerifiedSignature(Validity.Invalid, certificate);
            if (timestamps.IsIssuedHere(authority, token.TokenInfo.Timestamp)) signedAt = token.TokenInfo.Timestamp;
        }

        var trusted = certificates.IsIssuedHere(certificate, signedAt ?? time.GetUtcNow());
        return new VerifiedSignature(trusted ? Validity.Valid : Validity.Untrusted, certificate, signedAt);
    }

    private static class Paths
    {
        public const string SignedInfo = "/ds:Signature/ds:SignedInfo";
        public const string Value = "/ds:Signature/ds:SignatureValue";
        public const string Certificate = "/ds:Signature/ds:KeyInfo/ds:X509Data/ds:X509Certificate[1]";
        public const string DocumentDigest = SignedInfo + "/ds:Reference[1]/ds:DigestValue";
        public const string PropertiesDigest = SignedInfo + "/ds:Reference[2]/ds:DigestValue";
        public const string Properties = Qualifying + "/xades:SignedProperties";
        public const string CertificateDigest = Properties
            + "/xades:SignedSignatureProperties/xades:SigningCertificateV2/xades:Cert/xades:CertDigest/ds:DigestValue";
        public const string Timestamp = Qualifying + "/xades:UnsignedProperties/xades:UnsignedSignatureProperties"
            + "/xades:SignatureTimeStamp/xades:EncapsulatedTimeStamp";
        private const string Qualifying = "/ds:Signature/ds:Object/xades:QualifyingProperties";
    }

    private static XmlElement Find(XmlDocument xml, string path) =>
        xml.SelectNodes(path, Prefixes) is { Count: 1 } nodes
            ? (XmlElement)nodes[0]!
            : throw new CryptographicException($"The signature must have exactly one {path}.");

    private static byte[] Bytes(XmlDocument xml, string path) => Convert.FromBase64String(Find(xml, path).InnerText);

    private static string Algorithm(XmlDocument xml, string path) =>
        Find(xml, $"{Paths.SignedInfo}/{path}").GetAttribute("Algorithm");

    /// <summary>Exclusive canonicalization does not depend on the parents, so the element is processed on its own.</summary>
    private static byte[] Canonicalize(XmlElement element)
    {
        var transform = new XmlDsigExcC14NTransform();
        transform.LoadInput(Load(element.OuterXml));
        using var output = new MemoryStream();
        ((Stream)transform.GetOutput(typeof(Stream))).CopyTo(output);
        return output.ToArray();
    }

    private static XmlDocument Load(string text)
    {
        var xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        xml.LoadXml(text);
        return xml;
    }

    private static XElement Method(string name, string algorithm) => new(Ds + name, new XAttribute("Algorithm", algorithm));

    private static XmlNamespaceManager CreatePrefixes()
    {
        var prefixes = new XmlNamespaceManager(new NameTable());
        prefixes.AddNamespace("ds", Ds.NamespaceName);
        prefixes.AddNamespace("xades", Xades.NamespaceName);
        return prefixes;
    }
}
