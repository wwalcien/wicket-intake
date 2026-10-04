using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class LoginModel : PageModel
{
    private readonly UserManager<AppUser> _users;
    private readonly SignInManager<AppUser> _signIn;
    private readonly FirmDirectory _directory;
    private readonly TenantContext _tenant;

    public LoginModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, FirmDirectory directory, TenantContext tenant)
    {
        _users = users;
        _signIn = signIn;
        _directory = directory;
        _tenant = tenant;
    }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPost(string slug, string email, string password)
    {
        var user = await _users.FindByEmailAsync(email ?? "");
        if (user is null || !await _users.CheckPasswordAsync(user, password ?? ""))
        {
            ModelState.AddModelError(string.Empty, "wrong");
            return Page();
        }

        await _directory.OpenAsync(slug, user.Id);
        if (!_tenant.IsMember)
        {
            ModelState.AddModelError(string.Empty, "wrong");
            return Page();
        }

        if (user.TotpConfirmed)
        {
            Response.Cookies.Append("wicket-mfa", user.Id.ToString(), new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                MaxAge = TimeSpan.FromMinutes(5)
            });
            return RedirectToPage("Mfa", new { slug });
        }

        await _signIn.SignInAsync(user, isPersistent: false);
        return _tenant.Role == FirmRole.Applicant
            ? RedirectToPage("Mine", new { slug })
            : RedirectToPage("Work", new { slug });
    }
}
