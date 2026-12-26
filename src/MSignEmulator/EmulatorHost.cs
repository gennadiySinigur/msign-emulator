using CoreWCF;
using CoreWCF.Channels;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using MSignEmulator.Certificates;
using MSignEmulator.Contracts;
using MSignEmulator.Signing;

namespace MSignEmulator;

public static class EmulatorHost
{
    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var options = builder.Configuration.GetSection(EmulatorOptions.Section).Get<EmulatorOptions>() ?? new();
        var certificates = CertificateFiles.LoadOrCreate(options.DataPath, options.ServerNames);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = options.MaxMessageBytes;
            kestrel.ListenAnyIP(options.Port, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = certificates.Server;
                // Accept any client certificate, or none, so that a rejected client
                // gets an AuthenticationFailed fault and not a broken TLS connection.
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.AllowAnyClientCertificate();
            }));
        });

        builder.Services.AddServiceModelServices().AddServiceModelMetadata();
        // Makes the WSDL show the address the client used, which differs from ours behind a Docker port mapping.
        builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(new ClientSystems(
        [
            new ClientSystem("demo-system", certificates.Demo.SerialNumber),
            .. options.Systems.Select(s => new ClientSystem(s.Name, s.CertificateSerial)),
        ]));
        builder.Services.AddSingleton<SignRequestStore>();
        builder.Services.AddTransient<MSignService>();

        var app = builder.Build();
        app.UseServiceModel(services => services
            .AddService<MSignService>()
            .AddServiceEndpoint<MSignService, IMSign>(CreateBinding(options.MaxMessageBytes), "/MSign.svc"));
        app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpsGetEnabled = true;
        return app;
    }

    // MSign documents "WS-I Basic Profile 1.1 over HTTPS", which is basicHttpBinding in WCF.
    private static BasicHttpBinding CreateBinding(int maxMessageBytes) => new(BasicHttpSecurityMode.Transport)
    {
        Namespace = Xml.Namespace,
        MaxReceivedMessageSize = maxMessageBytes,
        MaxBufferSize = maxMessageBytes,
        ReaderQuotas = System.Xml.XmlDictionaryReaderQuotas.Max,
    };
}
