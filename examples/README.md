# Examples

Two small web applications that sign a text with MSign and verify the signature. Both do the same:

1. `POST /sign` hashes the text, calls `PostSignRequest` and sends the browser to the signing page.
2. `POST /callback` receives the user back, calls `GetSignResponse`, then `VerifySignatures`.

## Start the emulator

Run these commands in this folder, `examples`:

```shell
docker run -d --name msign-emulator -p 127.0.0.1:8443:8443 -p 127.0.0.1:8444:8444 ghcr.io/gennadiysinigur/msign-emulator:0.1
sleep 5
docker cp msign-emulator:/data/certs certs
```

The last command copies the test certificates, once the emulator has created them. A new container has new ones: delete the `certs` folder and copy again.

## .NET

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The example uses the official eGov client.

```shell
cd dotnet
dotnet run
```

Open <http://localhost:5001>.

## Node.js

You need [Node.js](https://nodejs.org) 20.19 or later. The example uses the [`soap`](https://www.npmjs.com/package/soap)
package, which reads the operations from the WSDL.

```shell
cd nodejs
npm ci
npm start
```

Open <http://localhost:3000>.

## In the browser

The browser warns about the certificate of the signing page, because it comes from the test CA of the emulator.
Continue anyway: the address is your own machine, `127.0.0.1`. Then choose a test person and click **Sign**, or try the
mobile signature with the PIN `1234`.

## With the real MSign

Change the addresses and the client certificate, and remove the emulator CA: `EmulatorCa` in the .NET settings,
`ca` in `server.js`. Your application must also use HTTPS, and pending requests should be kept in a database, not in memory.
The Node.js example loads the WSDL from the service, which the real MSign gives only to registered systems.
