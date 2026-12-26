using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MSignEmulator.Pages;

public abstract class PageBase : PageModel
{
    public Texts T { get; protected set; } = Texts.For(null);
}
