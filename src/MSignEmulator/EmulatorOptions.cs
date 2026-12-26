namespace MSignEmulator;

public sealed class EmulatorOptions
{
    public const string Section = "Emulator";

    /// <summary>HTTPS port. 0 picks a free one.</summary>
    public int Port { get; set; } = 8443;

    /// <summary>Where the generated certificates are kept.</summary>
    public string DataPath { get; set; } = "data";

    /// <summary>Extra DNS names or IP addresses for the server certificate. localhost is always included.</summary>
    public string[] ServerNames { get; set; } = [];

    /// <summary>Largest SOAP message, in bytes. The default fits a 100 MB batch encoded as Base64.</summary>
    public int MaxMessageBytes { get; set; } = 150 * 1024 * 1024;

    /// <summary>Client systems allowed in addition to the generated demo system.</summary>
    public ClientSystemOptions[] Systems { get; set; } = [];
}

public sealed class ClientSystemOptions
{
    public string Name { get; set; } = "";
    public string CertificateSerial { get; set; } = "";
}
