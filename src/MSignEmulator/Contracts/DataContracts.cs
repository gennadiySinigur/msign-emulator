using System.Runtime.Serialization;

namespace MSignEmulator.Contracts;

// Data contract members are serialized alphabetically, which is the element order MSign documents.
// Which members are required or left out when empty follows the official client; a test compares the two.
// Required members stay nullable here: a client can still send them as nil, and that must become
// an InvalidParameter fault instead of a crash.

[DataContract(Namespace = Xml.Namespace)]
public enum ContentType
{
    [EnumMember] Hash = 1,
    [EnumMember] Pdf,
}

[DataContract(Namespace = Xml.Namespace)]
public enum DelegatorType
{
    [EnumMember] None,
    [EnumMember] Person,
    [EnumMember] Organization,
}

[DataContract(Namespace = Xml.Namespace)]
public enum SignStatus
{
    [EnumMember] Pending,
    [EnumMember] Success,
    [EnumMember] Failure,
    [EnumMember] Expired,
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class SignRequest
{
    [DataMember(EmitDefaultValue = false)] public string? ContentDescription { get; set; }
    [DataMember(IsRequired = true)] public ContentType ContentType { get; set; }
    [DataMember(IsRequired = true)] public SignContent[]? Contents { get; set; }
    [DataMember(EmitDefaultValue = false)] public ExpectedSigner? ExpectedSigner { get; set; }
    [DataMember(IsRequired = true)] public string? ShortContentDescription { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? SignatureReason { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class SignContent
{
    [DataMember(IsRequired = true)] public byte[]? Content { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? CorrelationID { get; set; }
    [DataMember(EmitDefaultValue = false)] public bool MultipleSignatures { get; set; }
    [DataMember] public string? Name { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class ExpectedSigner
{
    [DataMember(EmitDefaultValue = false)] public int DelegatedRoleID { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? DelegatorID { get; set; }
    [DataMember(EmitDefaultValue = false)] public DelegatorType DelegatorType { get; set; }
    [DataMember(IsRequired = true)] public string? ID { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class SignResponse
{
    [DataMember] public string? Message { get; set; }
    [DataMember(IsRequired = true)] public SignResult[]? Results { get; set; }
    [DataMember(IsRequired = true)] public SignStatus Status { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class SignResult
{
    [DataMember(EmitDefaultValue = false)] public byte[]? Certificate { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? CorrelationID { get; set; }
    [DataMember(EmitDefaultValue = false)] public byte[]? Signature { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class VerificationRequest
{
    [DataMember(IsRequired = true)] public VerificationContent[]? Contents { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? Language { get; set; }
    [DataMember(IsRequired = true)] public ContentType SignedContentType { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class VerificationContent
{
    [DataMember(EmitDefaultValue = false)] public byte[]? Content { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? CorrelationID { get; set; }
    [DataMember(IsRequired = true)] public byte[]? Signature { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class VerificationResponse
{
    [DataMember(IsRequired = true)] public VerificationResult[]? Results { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class VerificationResult
{
    [DataMember(EmitDefaultValue = false)] public VerificationCertificate[]? Certificates { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? CorrelationID { get; set; }
    [DataMember(IsRequired = true)] public string? Message { get; set; }
    [DataMember(IsRequired = true)] public bool SignaturesValid { get; set; }
}

[DataContract(Namespace = Xml.Namespace)]
public sealed class VerificationCertificate
{
    [DataMember(IsRequired = true)] public byte[]? Certificate { get; set; }
    [DataMember(IsRequired = true)] public bool SignatureValid { get; set; }
    [DataMember(EmitDefaultValue = false)] public DateTime? SignedAt { get; set; }
    [DataMember(IsRequired = true)] public string? Subject { get; set; }
}
