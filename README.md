# msign-emulator

An **unofficial** local emulator of [MSign](https://msign.gov.md), the electronic signature service of the
Government of Moldova. It lets you develop and test an MSign integration without a registered system,
a STISC certificate or access to the eGov staging environment.

This project is not affiliated with the eGovernance Agency. Nothing it produces has legal value, and it does
not replace the final check against the eGov staging environment.

## Status

Early development. What works today:

- the SOAP operations `PostSignRequest`, `GetSignResponse` and `VerifySignatures`, with WSDL
- the documented fault codes: `AuthenticationFailed`, `AuthorizationFailed`, `InvalidParameter`, `RequestNotFound`
- client identification by certificate serial number, as in MSign
- a signing page in Romanian, Russian and English, with an emulated phone for the mobile signature
- the return to the application and all four statuses

Signatures are cryptographically real, but the certificates come from a test CA that is generated on your machine:

- a hash gets a detached XAdES-T signature
- a PDF gets an embedded signature with a timestamp, and can be signed again by other people
- `VerifySignatures` checks the signature, the content, the timestamp and the certificate

Automatic scenarios for CI are not ready yet.

## Run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```shell
dotnet run --project src/MSignEmulator
```

The service listens on `https://localhost:8443/MSign.svc`, and the WSDL is at
`https://localhost:8443/MSign.svc?singleWsdl`. The signing page is on a separate port, `8444`, so that browsers are
not asked for a client certificate. The first start creates these files in `src/MSignEmulator/data/certs`:

| File | Purpose |
|------|---------|
| `ca.crt` | Test CA certificate. Your application must trust it. |
| `demo-system.pfx` | Client certificate of a ready-made system. The password is `demo`. |
| `ca.pfx` | Private key of the test CA. Keep it on your machine. |

The CA is generated on your machine and is different for everyone. Trust it only on development machines,
and prefer trusting it for one process. On Linux, for example, point `SSL_CERT_FILE` at a bundle that includes it.

## Connect an application

With the official [`Egov.Integrations.MSign.Soap`](https://www.nuget.org/packages/Egov.Integrations.MSign.Soap)
client only the settings change:

```json
{
  "Certificate": { "Path": "certs/demo-system.pfx", "Password": "demo" },
  "MSignSoap": {
    "ApiAddress": "https://localhost:8443/MSign.svc",
    "FrontendAddress": "https://127.0.0.1:8444",
    "ServiceRootUrl": "https://localhost:5001"
  }
}
```

Use `127.0.0.1` in `FrontendAddress` when your application runs on `localhost`. MSign returns the user with a POST from
another site, and browsers do not attach `SameSite=Lax` cookies to it. Between two ports of `localhost` they do, so an
application that loses its session with the real MSign would seem to work.

## Sign

`PostSignRequest` returns a request ID. Send the browser to `https://127.0.0.1:8444/{requestID}` with `ReturnUrl` and,
optionally, `RelayState`, `lang`, `Instrument` and `MSISDN`, by GET or POST. The page offers:

- **Mobile signature.** Enter an IDNP and a phone number, compare the code, and type the PIN `1234` on the emulated phone.
  Nothing is sent to a real phone. Three wrong PINs fail the request.
- **Quick signature.** Choose a test person and sign with one click.
- **Other outcomes.** Refuse, or mark the request as expired.

If the request has an `ExpectedSigner` and somebody else signs, it fails.

## Verify

`VerifySignatures` accepts only signatures made by this emulator with the same `DataPath`. A signature that is intact but
has a foreign certificate, for example one from the real MSign, is reported as not valid with a message that says so.
If anything was added to a PDF after the last signature, all its signatures are reported as not valid.
Revocation is not checked.

## Settings

Set them in `appsettings.json`, or as environment variables such as `Emulator__Port`.

| Setting | Default | Meaning |
|---------|---------|---------|
| `Emulator:Port` | `8443` | HTTPS port of the SOAP service |
| `Emulator:WebPort` | `8444` | HTTPS port of the signing page |
| `Emulator:DataPath` | `data` | Folder for the generated certificates and the SQLite database |
| `Emulator:ServerNames` | empty | Extra host names or IP addresses for the server certificate |
| `Emulator:MaxMessageBytes` | 150 MB | Largest SOAP message |
| `Emulator:Systems` | empty | More client systems, each with a `Name` and a `CertificateSerial` |
| `Emulator:Persons` | two people | Test signers, each with a `Name` and an `Idnp` |
| `Emulator:MobilePin` | `1234` | PIN that the emulated phone accepts |
| `Emulator:PdfProfile` | `Mobile` | `Mobile`: `adbe.pkcs7.detached` with an embedded revocation list. `PadesT`: PAdES baseline T. |
| `Emulator:RevokedCertificates` | `0` | Fictional entries in the revocation list, about 37 bytes each. With `70000`, every PDF signature in the `Mobile` profile adds about 5 MB to the file. |
| `Emulator:SigningTimeOffsetMinutes` | `0` | Shift of the claimed signing time, to imitate a signer with a wrong clock. The timestamp stays correct. |
| `Emulator:RequestLifetimeMinutes` | `60` | Time until a pending request expires. The value in MSign is not documented. |

The emulator does not check who issued a client certificate, only that its serial number is registered.
Do not expose it to the internet.

## Differences from MSign

The public documentation is silent or contradictory in places. The emulator then does the following:

- **Hash length.** The API reference allows only SHA-1, while the README of the official client also lists SHA-256.
  The emulator accepts 20, 32, 48 and 64 bytes and logs a warning for SHA-1.
- **XML of a hash signature.** MSign does not publish a sample. The emulator puts the hash into the `DigestValue` of
  a reference to the document, and the name of the content, if there is one, into its `URI`. Do not depend on the exact XML.
- **PDF format.** The specification for signature providers requires PAdES-T, while mobile signatures can also have
  the older `adbe.pkcs7.detached` format. That is why there are two profiles.
- **Unreadable PDF.** A damaged or encrypted file is refused by `PostSignRequest` with `InvalidParameter`.
- **Missing elements.** A required element that is absent from the XML gives a generic `DeserializationFailed` fault,
  while an empty or invalid one gives `InvalidParameter`. What MSign does in the first case is not documented.
- **Expired requests.** The documentation describes the return to the application only for `Success` and `Failure`,
  so the page of an expired request does not return.
- **Several documents.** A mobile signature is confirmed once for the whole request. MSign can ask for each document.
- **Fault messages.** Codes follow the documentation, but the exact texts may differ.

## Sources

The emulator is written only from public sources: the
[eGov4Dev documentation](https://github.com/egov-moldova/egov4dev/tree/main/docs/guides/msign) and the MIT-licensed
official client.

## Test

The signing page is tested in Chromium, which has to be installed once:

```shell
dotnet build
pwsh tests/MSignEmulator.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test
```

## License

[MIT](LICENSE)
