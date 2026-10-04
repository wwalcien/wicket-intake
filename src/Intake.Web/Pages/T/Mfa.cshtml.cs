using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class MfaModel : PageModel
{
    private readonly UserManager<AppUser> _users;
    private readonly SignInManager<AppUser> _signIn;
    private readonly FirmDirectory _directory;
    private readonly TenantContext _tenant;
    private readonly IConfiguration _config;

    public MfaModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, FirmDirectory directory, TenantContext tenant, IConfiguration config)
    {
        _users = users;
        _signIn = signIn;
        _directory = directory;
        _tenant = tenant;
        _config = config;
    }

    public string? DemoCode { get; private set; }

    public IActionResult OnGet()
    {
        if (!Request.Cookies.ContainsKey("wicket-mfa"))
            return RedirectToPage("Login", new { slug = RouteData.Values["slug"] });
        if (_config.GetValue("Demo:ShowMfaCode", false))
            DemoCode = Totp.Code(Totp.DecodeBase32(DemoIds.TotpSecret), DateTimeOffset.UtcNow);
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, string code)
    {
        if (!Request.Cookies.TryGetValue("wicket-mfa", out var raw) || !Guid.TryParse(raw, out var userId))
            return RedirectToPage("Login", new { slug });
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user?.TotpSecret is null || !Totp.Verify(Totp.DecodeBase32(user.TotpSecret), code ?? "", DateTimeOffset.UtcNow))
        {
            ModelState.AddModelError(string.Empty, "code");
            if (_config.GetValue("Demo:ShowMfaCode", false))
                DemoCode = Totp.Code(Totp.DecodeBase32(DemoIds.TotpSecret), DateTimeOffset.UtcNow);
            return Page();
        }

        Response.Cookies.Delete("wicket-mfa");
        await _signIn.SignInAsync(user, isPersistent: false);
        await _directory.OpenAsync(slug, user.Id);
        return _tenant.Role == FirmRole.Applicant
            ? RedirectToPage("Mine", new { slug })
            : RedirectToPage("Work", new { slug });
    }
}
