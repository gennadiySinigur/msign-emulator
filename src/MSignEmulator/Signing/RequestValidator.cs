using MSignEmulator.Contracts;

namespace MSignEmulator.Signing;

/// <summary>Checks the limits given in the "Structures" section of the MSign API reference.</summary>
internal static class RequestValidator
{
    private static readonly string[] Languages = ["ro", "ru", "en"];

    // The API reference allows only SHA-1 (20 bytes); the README of the official client also lists SHA-256,
    // and the provider specification adds the rest of the SHA-2 and SHA-3 families.
    private static readonly int[] HashLengths = [20, 32, 48, 64];

    public static void Validate(SignRequest? request)
    {
        if (request is null) throw Missing("request");

        Required(request.ShortContentDescription, "ShortContentDescription", 90);
        Optional(request.ContentDescription, "ContentDescription", 512);
        Optional(request.SignatureReason, "SignatureReason", 255);

        var contents = NotEmpty(request.Contents, "Contents");
        UniqueCorrelationIds(contents.Select(c => c?.CorrelationID));
        foreach (var content in contents)
        {
            if (content is null) throw Missing("SignContent");
            Optional(content.Name, "Name", 256);
            Content(request.ContentType, content.Content, "Content");
        }

        if (request.ExpectedSigner is { } signer) Validate(signer);
    }

    public static void Validate(VerificationRequest? request)
    {
        if (request is null) throw Missing("request");
        Language(request.Language);

        var contents = NotEmpty(request.Contents, "Contents");
        UniqueCorrelationIds(contents.Select(c => c?.CorrelationID));
        foreach (var content in contents)
        {
            if (content is null) throw Missing("VerificationContent");
            if (content.Signature is not { Length: > 0 }) throw Missing("Signature");
            if (request.SignedContentType == ContentType.Hash) Content(ContentType.Hash, content.Content, "Content");
        }
    }

    /// <summary>Returns the language to answer in; MSign defaults to Romanian.</summary>
    public static string Language(string? language)
    {
        if (string.IsNullOrEmpty(language)) return "ro";
        return Languages.Contains(language)
            ? language
            : throw MSignFault.InvalidParameter("Language must be one of: ro, ru, en");
    }

    private static void Validate(ExpectedSigner signer)
    {
        if (string.IsNullOrWhiteSpace(signer.ID)) throw Missing("ExpectedSigner.ID");
        if (signer.ID.Length != 13 || !signer.ID.All(char.IsAsciiDigit))
            throw MSignFault.InvalidParameter("ExpectedSigner.ID must contain 13 digits");
        if (signer.DelegatorType != DelegatorType.None && string.IsNullOrWhiteSpace(signer.DelegatorID))
            throw MSignFault.InvalidParameter("ExpectedSigner.DelegatorID is required when DelegatorType is not None");
    }

    private static void Content(ContentType type, byte[]? content, string name)
    {
        if (content is not { Length: > 0 }) throw Missing(name);
        if (type == ContentType.Hash && !HashLengths.Contains(content.Length))
            throw MSignFault.InvalidParameter($"{name} must be a hash of 20, 32, 48 or 64 bytes");
        if (type == ContentType.Pdf && !content.AsSpan().StartsWith("%PDF-"u8))
            throw MSignFault.InvalidParameter($"{name} must be a PDF file");
    }

    private static void UniqueCorrelationIds(IEnumerable<string?> ids)
    {
        var seen = new HashSet<string>();
        foreach (var id in ids)
        {
            Optional(id, "CorrelationID", 36);
            if (!string.IsNullOrEmpty(id) && !seen.Add(id))
                throw MSignFault.InvalidParameter("CorrelationID must be unique within a request");
        }
    }

    private static T[] NotEmpty<T>(T[]? items, string name) =>
        items is { Length: > 0 } ? items : throw MSignFault.InvalidParameter($"{name} must have at least one element");

    private static void Required(string? value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) throw Missing(name);
        Optional(value, name, maxLength);
    }

    private static void Optional(string? value, string name, int maxLength)
    {
        if (value?.Length > maxLength)
            throw MSignFault.InvalidParameter($"{name} must not be longer than {maxLength} characters");
    }

    private static Exception Missing(string name) => MSignFault.InvalidParameter($"{name} is required");
}
