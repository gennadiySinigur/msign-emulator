using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using MSignEmulator.Contracts;
using MSignEmulator.Data;
using MSignEmulator.Signing;

namespace MSignEmulator.Pages;

public sealed class SignModel(
    SignRequestStore store, TestPersons persons, EmulatorOptions options, TimeProvider time) : PageBase
{
    public SignRequestEntity Data { get; private set; } = null!;
    public List<DocumentInfo> Documents { get; private set; } = [];
    public IEnumerable<Person> Persons => persons.For(Data.ExpectedSignerId);
    public string MobilePin => options.MobilePin;
    public string? MobileError { get; private set; }

    /// <summary>What the person typed into the mobile form, or what the application already knows.</summary>
    public string? MobileIdnp { get; private set; }
    public string? MobilePhone { get; private set; }

    /// <summary>The page reloads itself when the request expires or a scenario ends it.</summary>
    public int SecondsLeft => Math.Max(1, (int)Math.Ceiling((NextChange - time.GetUtcNow().UtcDateTime).TotalSeconds) + 1);

    private DateTime NextChange => Data.ScenarioDueAt < Data.ExpiresAt ? Data.ScenarioDueAt.Value : Data.ExpiresAt;

    public async Task<IActionResult> OnGetAsync(string id, string? lang)
    {
        if (Texts.Supported(lang) is { } language) await store.SetLanguageAsync(id.ToLowerInvariant(), language);
        return await LoadAsync(id) ?? await ShowAsync();
    }

    public async Task<IActionResult> OnPostSignAsync(string id, string? idnp)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        if (!Person.IsIdnp(idnp)) return BadRequest();
        await store.SignAsync(Data, persons.Get(idnp!));
        return Result();
    }

    public async Task<IActionResult> OnPostRefuseAsync(string id)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        await store.FailAsync(Data.Id, FailureReason.Cancelled);
        return Result();
    }

    public async Task<IActionResult> OnPostExpireAsync(string id)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        await store.ExpireAsync(Data.Id);
        return Result();
    }

    public async Task<IActionResult> OnPostMobileAsync(string id, string? idnp, string? phone)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        (MobileIdnp, MobilePhone) = (idnp?.Trim(), phone);
        var msisdn = NormalizePhone(phone);
        MobileError = !Person.IsIdnp(MobileIdnp) ? T.BadIdnp : msisdn is null ? T.BadPhone : null;
        if (MobileError is not null) return await ShowAsync();

        await store.SetMobileAsync(Data.Id, NewCode(), MobileIdnp, msisdn);
        return Self();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string id, string? pin)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        if (Data.VerificationCode is null) return Self();
        if (pin != options.MobilePin)
        {
            var left = await store.AddWrongPinAsync(Data.Id);
            if (left <= 0) return Result();
            MobileError = $"{T.WrongPinLeft} {left}";
            return await ShowAsync();
        }
        await store.SignAsync(Data, persons.Get(Data.MobileSignerId!));
        return Result();
    }

    public async Task<IActionResult> OnPostBackAsync(string id)
    {
        if (await LoadAsync(id) is { } redirect) return redirect;
        await store.SetMobileAsync(Data.Id, null, null, Data.Msisdn);
        return Self();
    }

    public static string NewCode() => RandomNumberGenerator.GetInt32(10_000).ToString("D4");

    /// <summary>Keeps the digits of a phone number written in any common way; null if it is not one.</summary>
    public static string? NormalizePhone(string? phone)
    {
        if (phone is null || phone.Any(c => !char.IsAsciiDigit(c) && !" +-()".Contains(c))) return null;
        var digits = string.Concat(phone.Where(char.IsAsciiDigit));
        return digits.Length is >= 8 and <= 15 ? digits : null;
    }

    private async Task<IActionResult?> LoadAsync(string id)
    {
        if (await store.FindAsync(id) is not { } request) return Redirect("/problem/notfound");
        Data = request;
        T = Texts.For(request.Language);
        return request.Status == SignStatus.Pending ? null : Result();
    }

    private async Task<IActionResult> ShowAsync()
    {
        Documents = await store.GetDocumentsAsync(Data);
        MobileIdnp ??= Data.ExpectedSignerId;
        MobilePhone ??= Data.Msisdn;
        return Page();
    }

    private RedirectResult Self() => Redirect($"/{Data.Id}/sign");
    private RedirectResult Result() => Redirect($"/{Data.Id}/result");
}
