using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class CodeModel : PageModel
{
    private readonly UserManager<AppUser> _users;
    private readonly SignInManager<AppUser> _signIn;
    private readonly FirmDirectory _directory;
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly FirmMail _mail;
    private readonly IWebHostEnvironment _env;

    public CodeModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, FirmDirectory directory, TenantContext tenant, CaseDesk desk, FirmMail mail, IWebHostEnvironment env)
    {
        _users = users;
        _signIn = signIn;
        _directory = directory;
        _tenant = tenant;
        _desk = desk;
        _mail = mail;
        _env = env;
    }

    public string? DemoCode { get; private set; }
    public string? Error { get; private set; }

    public IActionResult OnGet()
    {
        if (!Request.Cookies.ContainsKey("wicket-email-code"))
            return RedirectToPage("Login", new { slug = RouteData.Values["slug"] });
        DemoCode = TempData["sign-code"] as string;
        Error = TempData["sign-error"] as string;
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, string code)
    {
        if (!Request.Cookies.TryGetValue("wicket-email-code", out var raw) || !Guid.TryParse(raw, out var userId))
            return RedirectToPage("Login", new { slug });
        var result = await _desk.ConfirmSignInCodeAsync(userId, code);
        if (result.Error is not null)
        {
            Error = result.Error;
            return Page();
        }

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return RedirectToPage("Login", new { slug });
        Response.Cookies.Delete("wicket-email-code");
        await _signIn.SignInAsync(user, isPersistent: false);
        await _directory.OpenAsync(slug, user.Id);
        return result.CaseId is Guid caseId
            ? RedirectToPage("Form", new { slug, id = caseId })
            : RedirectToPage("Mine", new { slug });
    }

    public async Task<IActionResult> OnPostResend(string slug)
    {
        if (!Request.Cookies.TryGetValue("wicket-email-code", out var raw) || !Guid.TryParse(raw, out var userId))
            return RedirectToPage("Login", new { slug });
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user?.Email is null)
            return RedirectToPage("Login", new { slug });
        var issued = await _desk.BeginSignInCodeAsync(user.Id);
        if (issued.Error is not null || issued.Code is null)
        {
            Error = issued.Error ?? "The code could not be sent.";
            return Page();
        }

        if (_env.IsDevelopment())
            DemoCode = issued.Code;
        try
        {
            await _mail.SendSignInCodeAsync(user.Email, _tenant.Name, issued.Code, _tenant.ContactEmail);
        }
        catch (Exception ex)
        {
            Error = "The code could not be emailed. " + ex.Message;
        }

        return Page();
    }
}
