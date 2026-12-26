using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using MSignEmulator.Certificates;
using MSignEmulator.Signing;
using SimpleSign.PAdES.Inspection;

namespace MSignEmulator.Tests;

public sealed class SignatureTests : IDisposable
{
    private static readonly Person Ana = new() { Name = "Ana Test", Idnp = "2000000000001" };
    private static readonly Person Ion = new() { Name = "Ion Exemplu", Idnp = "2000000000002" };
    private static readonly byte[] Hash = SHA256.HashData("document"u8);

    private readonly string _dataPath = Directory.CreateTempSubdirectory("msign-emulator-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly Emulator _emulator;

    public SignatureTests() => _emulator = new Emulator(_dataPath, _time, new EmulatorOptions());

    public void Dispose() => Directory.Delete(_dataPath, recursive: true);

    [Theory]
    [InlineData(20)]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(64)]
    public void Hash_signature_is_valid(int length)
    {
        var hash = RandomNumberGenerator.GetBytes(length);
        var signature = _emulator.Xades.Sign(hash, "Договор \"1\" & <2>.pdf", _emulator.Signer(Ana));

        AssertValid(Assert.Single(_emulator.Xades.Verify(signature, hash)), Ana);
    }

    [Fact]
    public void Another_hash_is_rejected()
    {
        var signature = _emulator.Xades.Sign(Hash, null, _emulator.Signer(Ana));

        Assert.Equal(Validity.Invalid, _emulator.Xades.Verify(signature, SHA256.HashData("other"u8)).Single().Validity);
    }

    // Each case changes one part that the signature or the timestamp must protect.
    [Theory]
    [InlineData("<xades:SigningTime>2", "<xades:SigningTime>1")]
    [InlineData("application/octet-stream", "application/octet-strean")]
    [InlineData("URI=\"document\"", "URI=\"documenT\"")]
    [InlineData("<ds:Object>", "<ds:Object><xades:SignedProperties xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\" /></ds:Object><ds:Object><xades:QualifyingProperties xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\"><xades:SignedProperties /></xades:QualifyingProperties></ds:Object><ds:Object>")]
    [InlineData("<ds:Signature ", "<!DOCTYPE x><ds:Signature ")]
    [InlineData("</ds:Signature>", "")]
    public void Changed_hash_signature_is_rejected(string original, string changed)
    {
        var xml = Encoding.UTF8.GetString(_emulator.Xades.Sign(Hash, null, _emulator.Signer(Ana)));
        Assert.Contains(original, xml);
        var bytes = Encoding.UTF8.GetBytes(xml.Replace(original, changed));

        Assert.Equal(Validity.Invalid, _emulator.Xades.Verify(bytes, Hash).Single().Validity);
    }

    [Fact]
    public void Timestamp_of_another_signature_is_rejected()
    {
        var first = Encoding.UTF8.GetString(_emulator.Xades.Sign(Hash, null, _emulator.Signer(Ana)));
        var second = Encoding.UTF8.GetString(_emulator.Xades.Sign(Hash, null, _emulator.Signer(Ana)));
        var mixed = first.Replace(Timestamp(first), Timestamp(second));

        Assert.Equal(Validity.Invalid, _emulator.Xades.Verify(Encoding.UTF8.GetBytes(mixed), Hash).Single().Validity);

        static string Timestamp(string xml) =>
            xml.Split("<xades:EncapsulatedTimeStamp>")[1].Split("</xades:EncapsulatedTimeStamp>")[0];
    }

    [Theory]
    [InlineData(PdfProfile.Mobile, "adbe.pkcs7.detached")]
    [InlineData(PdfProfile.PadesT, "ETSI.CAdES.detached")]
    public async Task Pdf_signature_is_valid_and_has_the_chosen_format(PdfProfile profile, string subFilter)
    {
        var emulator = new Emulator(_dataPath, _time, new EmulatorOptions { PdfProfile = profile });
        var original = TestPdf.Create();
        var signed = await emulator.Pdf.SignAsync(original, emulator.Signer(Ana), "Aprobat (да)");

        AssertValid(Assert.Single(await emulator.Pdf.VerifyAsync(signed)), Ana);
        Assert.True(signed.AsSpan().StartsWith(original));

        var info = (await PdfSignatureInspector.InspectAsync(new MemoryStream(signed),
            cancellationToken: TestContext.Current.CancellationToken)).Signatures.Single();
        Assert.Equal(subFilter, info.SubFilter);
        Assert.Equal("Aprobat (да)", info.Reason);

        var data = (await PadesExtractor.ExtractAsync(signed, ct: TestContext.Current.CancellationToken)).Single();
        var cms = new SignedCms(new ContentInfo(data.SignedData), detached: true);
        cms.Decode(data.CmsSignature);
        var attributes = cms.SignerInfos[0].SignedAttributes.Cast<CryptographicAttributeObject>().Select(a => a.Oid.Value);
        var mobile = profile == PdfProfile.Mobile;
        Assert.Equal(mobile, attributes.Contains("1.2.840.113583.1.1.8"));           // revocation list
        Assert.Equal(mobile, attributes.Contains("1.2.840.113549.1.9.5"));           // signing time
        Assert.Equal(!mobile, attributes.Contains("1.2.840.113549.1.9.16.2.47"));    // signing certificate
    }

    [Fact]
    public async Task Pdf_can_be_signed_by_two_people()
    {
        var once = await _emulator.Pdf.SignAsync(TestPdf.Create(), _emulator.Signer(Ana), null);
        var twice = await _emulator.Pdf.SignAsync(once, _emulator.Signer(Ion), null);

        var signatures = await _emulator.Pdf.VerifyAsync(twice);

        Assert.Equal(2, signatures.Count);
        Assert.All(signatures, s => Assert.Equal(Validity.Valid, s.Validity));
        Assert.Contains(signatures, s => s.Certificate!.Subject.Contains(Ana.Idnp));
        Assert.Contains(signatures, s => s.Certificate!.Subject.Contains(Ion.Idnp));
    }

    [Fact]
    public async Task Changed_pdf_is_rejected()
    {
        var signed = await _emulator.Pdf.SignAsync(TestPdf.Create(), _emulator.Signer(Ana), null);
        signed[signed.AsSpan().IndexOf("%xxx"u8) + 1] = (byte)'y';

        Assert.Equal(Validity.Invalid, (await _emulator.Pdf.VerifyAsync(signed)).Single().Validity);
    }

    [Fact]
    public async Task Bytes_added_after_the_signature_are_rejected()
    {
        var signed = await _emulator.Pdf.SignAsync(TestPdf.Create(), _emulator.Signer(Ana), null);

        Assert.Equal(Validity.Invalid, (await _emulator.Pdf.VerifyAsync([.. signed, .. "\n% added\n"u8])).Single().Validity);
    }

    [Fact]
    public async Task Unsigned_pdf_has_no_signatures() =>
        Assert.Empty(await _emulator.Pdf.VerifyAsync(TestPdf.Create()));

    [Fact]
    public async Task Signature_of_another_emulator_is_not_trusted()
    {
        var otherPath = Directory.CreateTempSubdirectory("msign-emulator-").FullName;
        try
        {
            var other = new Emulator(otherPath, _time, new EmulatorOptions());
            var pdf = await other.Pdf.SignAsync(TestPdf.Create(), other.Signer(Ana), null);
            var xml = other.Xades.Sign(Hash, null, other.Signer(Ana));

            Assert.Equal(Validity.Untrusted, (await _emulator.Pdf.VerifyAsync(pdf)).Single().Validity);
            Assert.Equal(Validity.Untrusted, _emulator.Xades.Verify(xml, Hash).Single().Validity);
        }
        finally
        {
            Directory.Delete(otherPath, recursive: true);
        }
    }

    [Fact]
    public async Task Long_revocation_list_makes_the_signature_larger()
    {
        var emulator = new Emulator(_dataPath, _time, new EmulatorOptions { RevokedCertificates = 5000 });
        var signed = await emulator.Pdf.SignAsync(TestPdf.Create(), emulator.Signer(Ana), null);

        AssertValid(Assert.Single(await emulator.Pdf.VerifyAsync(signed)), Ana);
        Assert.InRange(signed.Length, 300_000, 600_000);
    }

    private void AssertValid(VerifiedSignature signature, Person signer)
    {
        Assert.Equal(Validity.Valid, signature.Validity);
        Assert.Contains(signer.Idnp, signature.Certificate!.Subject);
        Assert.Equal(_time.GetUtcNow(), signature.SignedAt!.Value, TimeSpan.FromSeconds(1));
    }

    private sealed class Emulator
    {
        private readonly CertificateFiles _certificates;

        public Emulator(string dataPath, TimeProvider time, EmulatorOptions options)
        {
            _certificates = CertificateFiles.LoadOrCreate(dataPath, [], options.RevokedCertificates);
            var timestamps = new TimestampAuthority(_certificates, time);
            Xades = new XadesSignatures(_certificates, timestamps, options, time);
            Pdf = new PdfSignatures(_certificates, timestamps, options, time);
        }

        public XadesSignatures Xades { get; }
        public PdfSignatures Pdf { get; }
        public X509Certificate2 Signer(Person person) => _certificates.GetSigner(person);
    }
}
