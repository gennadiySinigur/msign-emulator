using CoreWCF;
using CoreWCF.Channels;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.EntityFrameworkCore;
using MSignEmulator.Certificates;
using MSignEmulator.Contracts;
using MSignEmulator.Control;
using MSignEmulator.Data;
using MSignEmulator.Pages;
using MSignEmulator.Signing;

namespace MSignEmulator;

public static class EmulatorHost
{
    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            // Razor Pages are looked up in this assembly, which is not the entry assembly in tests.
            ApplicationName = typeof(EmulatorHost).Assembly.GetName().Name,
        });
        var options = builder.Configuration.GetSection(EmulatorOptions.Section).Get<EmulatorOptions>() ?? new();
        var certificates = CertificateFiles.LoadOrCreate(options.DataPath, options.ServerNames, options.RevokedCertificates);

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
            kestrel.ListenAnyIP(options.WebPort, listen => listen.UseHttps(certificates.Server));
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
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(certificates);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDbContextFactory<EmulatorDb>(db =>
            db.UseSqlite($"Data Source={Path.Combine(options.DataPath, "msign-emulator.db")}"));
        builder.Services.AddSingleton<TestPersons>();
        builder.Services.AddSingleton<TimestampAuthority>();
        builder.Services.AddSingleton<XadesSignatures>();
        builder.Services.AddSingleton<PdfSignatures>();
        builder.Services.AddSingleton<SignRequestStore>();
        builder.Services.AddSingleton<ScenarioStore>();
        builder.Services.AddSingleton<SoapJournal>();
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(options.DataPath, "keys")));
        builder.Services.AddRazorPages();
        builder.Services.AddTransient<MSignService>();

        var app = builder.Build();
        app.Services.GetRequiredService<TestPersons>(); // reports wrong settings at start
        using (var db = app.Services.GetRequiredService<IDbContextFactory<EmulatorDb>>().CreateDbContext())
            db.Prepare(app.Logger);

        app.UseWhen(http => http.Request.Path.StartsWithSegments("/MSign.svc"), branch =>
            branch.Use(app.Services.GetRequiredService<SoapJournal>().RecordAsync));
        app.UseServiceModel(services => services
            .AddService<MSignService>()
            .AddServiceEndpoint<MSignService, IMSign>(CreateBinding(options.MaxMessageBytes), "/MSign.svc"));
        app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpsGetEnabled = true;
        app.MapSigningEntry();
        app.MapControlApi();
        app.MapRazorPages();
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
