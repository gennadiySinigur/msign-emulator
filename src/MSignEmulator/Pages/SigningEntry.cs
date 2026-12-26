using MSignEmulator.Contracts;
using MSignEmulator.Signing;

namespace MSignEmulator.Pages;

/// <summary>
/// The address applications send the browser to: POST or GET /{requestID}. It stores the parameters and
/// redirects to the page, so the page can be reloaded without sending the application's form again.
/// </summary>
internal static class SigningEntry
{
    private static readonly string[] Instruments =
        ["mobile", "moldsign", "nationalid", "securesign", "tax", "mobisign"];

    public static void MapSigningEntry(this WebApplication app) =>
        app.MapMethods("/{id:length(32)}", ["GET", "POST"], OpenAsync);

    private static async Task<IResult> OpenAsync(
        string id, HttpContext http, SignRequestStore store, ILogger<SignRequestStore> logger)
    {
        // Both collections ignore the case of names: the documentation says ReturnUrl, the official client returnUrl.
        var form = http.Request.HasFormContentType ? await http.Request.ReadFormAsync() : null;
        string? Parameter(string name) =>
            form?[name].FirstOrDefault() is { Length: > 0 } posted ? posted
            : http.Request.Query[name].FirstOrDefault() is { Length: > 0 } query ? query : null;

        var language = Texts.Supported(Parameter("lang")) ?? "ro";
        var request = await store.FindAsync(id);
        if (request is null) return Problem("notfound", language);

        // Only web addresses: the page puts this value into a form action.
        var validReturnUrl = Uri.TryCreate(Parameter("ReturnUrl"), UriKind.Absolute, out var returnUrl)
            && (returnUrl.Scheme == Uri.UriSchemeHttps || returnUrl.Scheme == Uri.UriSchemeHttp);
        if (request.Status != SignStatus.Pending)
        {
            if (validReturnUrl)
                await store.OpenCompletedAsync(request.Id, returnUrl!.OriginalString, Parameter("RelayState"), language);
            return SeeOther($"/{request.Id}/result");
        }
        if (!validReturnUrl) return Problem("returnurl", language);

        var instrument = Parameter("Instrument")?.ToLowerInvariant();
        if (instrument is not null && !Instruments.Contains(instrument))
        {
            logger.LogWarning("Unknown signing instrument '{Instrument}' is ignored", instrument.ReplaceLineEndings(" "));
            instrument = null;
        }

        var msisdn = SignModel.NormalizePhone(Parameter("MSISDN"));
        await store.OpenAsync(
            request.Id, returnUrl!.OriginalString, Parameter("RelayState"), language, instrument, msisdn);

        // As documented, "mobile" skips the choice of instrument only when both the phone and the signer are known.
        if (instrument == "mobile" && msisdn is not null && request.ExpectedSignerId is { } signer)
            await store.SetMobileAsync(request.Id, SignModel.NewCode(), signer, msisdn);

        return SeeOther($"/{request.Id}/sign");
    }

    private static IResult Problem(string kind, string language) => SeeOther($"/problem/{kind}?lang={language}");

    // 303 turns the application's POST into a GET.
    private static IResult SeeOther(string path) => new SeeOtherResult(path);

    private sealed class SeeOtherResult(string path) : IResult
    {
        public Task ExecuteAsync(HttpContext http)
        {
            http.Response.StatusCode = StatusCodes.Status303SeeOther;
            http.Response.Headers.Location = path;
            return Task.CompletedTask;
        }
    }
}
