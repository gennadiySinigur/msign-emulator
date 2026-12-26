namespace MSignEmulator.Testcontainers;

/// <summary>How a sign request ends.</summary>
public enum SigningOutcome
{
    /// <summary>The documents are signed.</summary>
    Success,

    /// <summary>The person refuses.</summary>
    Cancelled,

    /// <summary>The person enters a wrong PIN too many times.</summary>
    WrongPin,

    /// <summary>Somebody else tries to sign instead of the expected signer.</summary>
    SignerMismatch,

    /// <summary>Nobody signs in time.</summary>
    Expired,
}

/// <summary>SOAP faults that MSign documents.</summary>
public enum SoapFault
{
    /// <summary>The client certificate is unknown.</summary>
    AuthenticationFailed,

    /// <summary>The system may not do this.</summary>
    AuthorizationFailed,

    /// <summary>A parameter is wrong.</summary>
    InvalidParameter,

    /// <summary>There is no such request.</summary>
    RequestNotFound,
}

/// <summary>
/// What happens to requests that are posted later. Set either <see cref="Outcome" /> or <see cref="Fault" />.
/// </summary>
public sealed record SigningScenario
{
    /// <summary>How the request ends.</summary>
    public SigningOutcome? Outcome { get; init; }

    /// <summary><c>PostSignRequest</c> answers with this fault, and no request is created.</summary>
    public SoapFault? Fault { get; init; }

    /// <summary>IDNP of the signer; by default the expected signer, or the first test person.</summary>
    public string? Signer { get; init; }

    /// <summary>How long the request stays pending, in milliseconds.</summary>
    public int DelayMs { get; init; }

    /// <summary>How many requests it applies to. Null means all of them.</summary>
    public int? Uses { get; init; }

    /// <summary>Applies only to this system. Null means every system.</summary>
    public string? ClientSystem { get; init; }
}
