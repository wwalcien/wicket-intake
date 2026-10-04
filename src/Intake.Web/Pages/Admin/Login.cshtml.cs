using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.Admin;

public class AdminLoginModel : PageModel
{
    private readonly UserManager<AppUser> _users;
    private readonly SignInManager<AppUser> _signIn;
    private readonly IConfiguration _config;

    public AdminLoginModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, IConfiguration config)
    {
        _users = users;
        _signIn = signIn;
        _config = config;
    }

    public string? DemoCode { get; private set; }

    public void OnGet()
    {
        if (_config.GetValue("Demo:ShowMfaCode", false))
            DemoCode = Totp.Code(Totp.DecodeBase32(DemoIds.TotpSecret), DateTimeOffset.UtcNow);
    }

    public async Task<IActionResult> OnPost(string email, string password, string code)
    {
        var user = await _users.FindByEmailAsync(email ?? "");
        if (user is null || !user.IsPlatformAdmin || !await _users.CheckPasswordAsync(user, password ?? "") || user.TotpSecret is null || !Totp.Verify(Totp.DecodeBase32(user.TotpSecret), code ?? "", DateTimeOffset.UtcNow))
        {
            ModelState.AddModelError(string.Empty, "wrong");
            OnGet();
            return Page();
        }

        await _signIn.SignInAsync(user, isPersistent: false);
        return RedirectToPage("Notices");
    }
}
