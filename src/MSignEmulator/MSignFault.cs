using CoreWCF;

namespace MSignEmulator;

/// <summary>SOAP faults with the codes listed in the MSign API reference.</summary>
internal static class MSignFault
{
    public static FaultException AuthenticationFailed(string reason) => Create("AuthenticationFailed", reason);
    public static FaultException AuthorizationFailed(string reason) => Create("AuthorizationFailed", reason);
    public static FaultException InvalidParameter(string reason) => Create("InvalidParameter", reason);
    public static FaultException RequestNotFound() => Create("RequestNotFound", "Cannot find such request");

    private static FaultException Create(string code, string reason) =>
        new(new FaultReason(reason), new FaultCode(code), action: null);
}
