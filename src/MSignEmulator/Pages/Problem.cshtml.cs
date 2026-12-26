namespace MSignEmulator.Pages;

public sealed class ProblemModel : PageBase
{
    public bool IsNotFound { get; private set; }

    public void OnGet(string kind, string? lang)
    {
        T = Texts.For(Texts.Supported(lang));
        IsNotFound = kind == "notfound";
        Response.StatusCode = IsNotFound ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
    }
}
