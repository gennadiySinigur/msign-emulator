using Microsoft.AspNetCore.Mvc;
using MSignEmulator.Contracts;
using MSignEmulator.Data;
using MSignEmulator.Signing;

namespace MSignEmulator.Pages;

public sealed class ResultModel(SignRequestStore store) : PageBase
{
    public SignRequestEntity Data { get; private set; } = null!;

    /// <summary>MSign documents the callback only for Success and Failure, so an expired request has none.</summary>
    public string? ReturnUrl => Data.Status == SignStatus.Expired ? null : Data.ReturnUrl;

    public async Task<IActionResult> OnGetAsync(string id, string? lang)
    {
        if (Texts.Supported(lang) is { } language) await store.SetLanguageAsync(id.ToLowerInvariant(), language);
        if (await store.FindAsync(id) is not { } request) return Redirect("/problem/notfound");
        if (request.Status == SignStatus.Pending) return Redirect($"/{request.Id}/sign");
        Data = request;
        T = Texts.For(request.Language);
        return Page();
    }
}
