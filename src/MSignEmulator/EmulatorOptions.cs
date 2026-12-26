using MSignEmulator.Signing;

namespace MSignEmulator;

public sealed class EmulatorOptions
{
    public const string Section = "Emulator";

    /// <summary>HTTPS port of the SOAP service. It asks for a client certificate. 0 picks a free port.</summary>
    public int Port { get; set; } = 8443;

    /// <summary>
    /// HTTPS port of the signing page. Separate, as in MSign, so that browsers are not asked for a certificate.
    /// </summary>
    public int WebPort { get; set; } = 8444;

    /// <summary>Where the generated certificates and the database are kept.</summary>
    public string DataPath { get; set; } = "data";

    /// <summary>Extra DNS names or IP addresses for the server certificate. localhost is always included.</summary>
    public string[] ServerNames { get; set; } = [];

    /// <summary>Largest SOAP message, in bytes. The default fits a 100 MB batch encoded as Base64.</summary>
    public int MaxMessageBytes { get; set; } = 150 * 1024 * 1024;

    /// <summary>Client systems allowed in addition to the generated demo system.</summary>
    public ClientSystemOptions[] Systems { get; set; } = [];

    /// <summary>Fictional signers. Two are provided when the list is empty.</summary>
    public Person[] Persons { get; set; } = [];

    /// <summary>PIN that the emulated phone accepts.</summary>
    public string MobilePin { get; set; } = "1234";

    /// <summary>Format of PDF signatures.</summary>
    public PdfProfile PdfProfile { get; set; } = PdfProfile.Mobile;

    /// <summary>
    /// Fictional entries in the certificate revocation list, about 37 bytes each. The Mobile profile embeds the list,
    /// so this makes signed files as large as real ones, where the list can take megabytes.
    /// </summary>
    public int RevokedCertificates { get; set; }

    /// <summary>Added to the time that a signature claims, to imitate signers with a wrong clock or time zone.</summary>
    public int SigningTimeOffsetMinutes { get; set; }

    /// <summary>
    /// Ends every request in this way without a person, unless a scenario says otherwise. Empty waits for a person.
    /// </summary>
    public Outcome? DefaultOutcome { get; set; }

    /// <summary>How many SOAP calls the journal keeps. 0 turns it off.</summary>
    public int JournalSize { get; set; } = 1000;

    /// <summary>How long a request waits for the signer. MSign does not document its value.</summary>
    public int RequestLifetimeMinutes { get; set; } = 60;
}

public sealed class ClientSystemOptions
{
    public string Name { get; set; } = "";
    public string CertificateSerial { get; set; } = "";
}
