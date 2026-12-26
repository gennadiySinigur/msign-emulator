using System.Security.Cryptography.X509Certificates;

namespace MSignEmulator;

public sealed record ClientSystem(string Name, string CertificateSerial);

/// <summary>
/// Registered service consumers. MSign identifies a system by the serial number of its client certificate,
/// so the emulator does the same and does not check who issued the certificate.
/// </summary>
public sealed class ClientSystems
{
    private readonly Dictionary<string, ClientSystem> _bySerial = [];

    public ClientSystems(IEnumerable<ClientSystem> systems)
    {
        foreach (var system in systems)
        {
            var serial = Normalize(system.CertificateSerial);
            if (serial.Length == 0 || !serial.All(char.IsAsciiHexDigit))
                throw new InvalidOperationException(
                    $"Client system '{system.Name}' has an invalid certificate serial number: '{system.CertificateSerial}'.");
            if (!_bySerial.TryAdd(serial, system with { CertificateSerial = serial }))
                throw new InvalidOperationException($"Certificate serial number {serial} is registered twice.");
        }
    }

    public bool Contains(string name) => _bySerial.Values.Any(s => s.Name == name);

    public ClientSystem? Find(X509Certificate2 certificate) =>
        _bySerial.GetValueOrDefault(Normalize(certificate.SerialNumber));

    // Tools print the same serial as "0A:1B", "0a 1b" or "A1B".
    private static string Normalize(string serial) =>
        serial.Replace(":", "").Replace(" ", "").ToUpperInvariant().TrimStart('0');
}
