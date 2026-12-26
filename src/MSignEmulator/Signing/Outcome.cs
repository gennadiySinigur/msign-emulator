namespace MSignEmulator.Signing;

/// <summary>How a request can end without a person at the signing page.</summary>
public enum Outcome
{
    Success,
    Cancelled,
    WrongPin,
    SignerMismatch,
    Expired,
}

/// <summary>Fault codes from the MSign API reference.</summary>
public enum FaultCode
{
    AuthenticationFailed,
    AuthorizationFailed,
    InvalidParameter,
    RequestNotFound,
}
