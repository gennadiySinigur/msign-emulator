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

What does not work yet:

- there is no signing page, so every request stays `Pending`
- no signatures are created
- `VerifySignatures` always answers that the signature is not valid
- requests are kept in memory and lost on restart

## Run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```shell
dotnet run --project src/MSignEmulator
```

The service listens on `https://localhost:8443/MSign.svc`, and the WSDL is at
`https://localhost:8443/MSign.svc?singleWsdl`. The first start creates these files in `src/MSignEmulator/data/certs`:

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
    "FrontendAddress": "https://localhost:8443",
    "ServiceRootUrl": "https://localhost:5001"
  }
}
```

## Settings

Set them in `appsettings.json`, or as environment variables such as `Emulator__Port`.

| Setting | Default | Meaning |
|---------|---------|---------|
| `Emulator:Port` | `8443` | HTTPS port |
| `Emulator:DataPath` | `data` | Folder for the generated certificates |
| `Emulator:ServerNames` | empty | Extra host names or IP addresses for the server certificate |
| `Emulator:MaxMessageBytes` | 150 MB | Largest SOAP message |
| `Emulator:Systems` | empty | More client systems, each with a `Name` and a `CertificateSerial` |

The emulator does not check who issued a client certificate, only that its serial number is registered.
Do not expose it to the internet.

## Differences from MSign

The public documentation is silent or contradictory in places. The emulator then does the following:

- **Hash length.** The API reference allows only SHA-1, while the README of the official client also lists SHA-256.
  The emulator accepts 20, 32, 48 and 64 bytes and logs a warning for SHA-1.
- **Missing elements.** A required element that is absent from the XML gives a generic `DeserializationFailed` fault,
  while an empty or invalid one gives `InvalidParameter`. What MSign does in the first case is not documented.
- **Fault messages.** Codes follow the documentation, but the exact texts may differ.

## Sources

The emulator is written only from public sources: the
[eGov4Dev documentation](https://github.com/egov-moldova/egov4dev/tree/main/docs/guides/msign) and the MIT-licensed
official client.

## Test

```shell
dotnet test
```

## License

[MIT](LICENSE)
