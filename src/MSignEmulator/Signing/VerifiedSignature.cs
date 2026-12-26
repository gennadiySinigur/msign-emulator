using System.Security.Cryptography.X509Certificates;

namespace MSignEmulator.Signing;

public enum Validity
{
    Valid,

    /// <summary>The signature is broken, or the content was changed after signing.</summary>
    Invalid,

    /// <summary>The signature is intact, but its certificate comes from somewhere else, for example from MSign.</summary>
    Untrusted,
}

/// <param name="Certificate">Null when the signature is too damaged to find it.</param>
/// <param name="SignedAt">Time from a valid timestamp; null if there is none.</param>
public sealed record VerifiedSignature(Validity Validity, X509Certificate2? Certificate = null, DateTimeOffset? SignedAt = null);
