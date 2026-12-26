import { createHash, randomUUID } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { createServer } from 'node:http';
import https from 'node:https';
import soap from 'soap';

const apiAddress = process.env.MSIGN_API ?? 'https://localhost:8443/MSign.svc';
const frontendAddress = process.env.MSIGN_FRONTEND ?? 'https://127.0.0.1:8444';
const certs = new URL('../certs/', import.meta.url);
const port = 3000;

if (!existsSync(new URL('demo-system.pfx', certs)) || !existsSync(new URL('ca.crt', certs))) {
  console.error(`The emulator certificates are missing. Start the emulator, then run in this folder:
  docker cp msign-emulator:/data/certs ../certs`);
  process.exit(1);
}

// The client certificate identifies this system. "ca" is only for the emulator: leave it out with the real MSign.
const tls = {
  pfx: readFileSync(new URL('demo-system.pfx', certs)),
  passphrase: 'demo',
  ca: readFileSync(new URL('ca.crt', certs)),
};
const msign = await soap.createClientAsync(`${apiAddress}?singleWsdl`, {
  endpoint: apiAddress,
  wsdl_options: { httpsAgent: new https.Agent(tls) },
});
msign.setSecurity(new soap.ClientSSLSecurityPFX(tls.pfx, tls.passphrase, { ca: tls.ca }));

// Sign requests that wait for the return of the browser, by RelayState. MSign returns the user with a POST from another
// site, and browsers do not attach SameSite=Lax cookies to it. So the state is found by RelayState, not by a cookie.
const pending = new Map();

async function sign(form) {
  const hash = createHash('sha256').update(form.get('text') ?? '').digest('base64');
  // SOAP fields have a fixed order: the one in the WSDL.
  const [{ PostSignRequestResult: requestId }] = await msign.PostSignRequestAsync({
    request: {
      ContentType: 'Hash',
      Contents: { SignContent: [{ Content: hash, Name: 'text.txt' }] },
      ShortContentDescription: 'Text from the example application',
    },
  });

  const relayState = randomUUID();
  pending.set(relayState, { requestId, hash });
  const query = new URLSearchParams({
    ReturnUrl: `http://localhost:${port}/callback`, RelayState: relayState, lang: 'en',
  });
  return { status: 303, location: `${frontendAddress}/${requestId}?${query}` };
}

async function callback(form) {
  // The browser brings these values, so they only select a request. The result comes from MSign itself.
  const request = pending.get(form.get('RelayState'));
  if (!request || request.requestId !== form.get('RequestID')) return page('<p>Unknown sign request.</p>', 400);
  pending.delete(form.get('RelayState'));

  const [{ GetSignResponseResult: response }] = await msign.GetSignResponseAsync({
    requestID: request.requestId, language: 'en',
  });
  if (response.Status !== 'Success') return page(`<p>Not signed: ${response.Status}. ${escape(response.Message)}</p>`);

  const [{ VerifySignaturesResult: verification }] = await msign.VerifySignaturesAsync({
    request: {
      Contents: {
        VerificationContent: [{ Content: request.hash, Signature: response.Results.SignResult[0].Signature }],
      },
      Language: 'en',
      SignedContentType: 'Hash',
    },
  });
  const [result] = verification.Results.VerificationResult;
  return page(`<p>${escape(result.Message)}</p>
    <p>Signer: ${escape(result.Certificates?.VerificationCertificate[0].Subject)}</p>`);
}

const start = () => page(`<form method="post" action="/sign">
    <p><textarea name="text" rows="4" cols="50">I agree to the terms.</textarea></p>
    <button>Sign with MSign</button>
  </form>`);

const routes = { 'GET /': start, 'POST /sign': sign, 'POST /callback': callback };

createServer(async (request, response) => {
  let answer;
  try {
    const chunks = [];
    for await (const chunk of request) chunks.push(chunk);
    const route = routes[`${request.method} ${request.url}`];
    answer = route
      ? await route(new URLSearchParams(Buffer.concat(chunks).toString()))
      : page('<p>Not found.</p>', 404);
  } catch (error) {
    console.error(error.message);
    answer = page('<p>MSign did not answer as expected. See the console.</p>', 502);
  }
  response.writeHead(answer.status, answer.location
    ? { Location: answer.location }
    : { 'Content-Type': 'text/html; charset=utf-8' });
  response.end(answer.body);
}).listen(port, 'localhost', () => console.log(`Open http://localhost:${port}`));

function page(body, status = 200) {
  return {
    status,
    body: `<!doctype html><html lang="en"><title>MSign example</title><h1>MSign example</h1>${body}<p><a href="/">Start again</a></p></html>`,
  };
}

function escape(text) {
  return String(text ?? '').replace(/[&<>"']/g, (character) => `&#${character.charCodeAt(0)};`);
}
