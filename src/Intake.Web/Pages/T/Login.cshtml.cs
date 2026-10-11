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
    private readonly CaseDesk _desk;
    private readonly FirmMail _mail;
    private readonly IWebHostEnvironment _env;

    public LoginModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, FirmDirectory directory, TenantContext tenant, CaseDesk desk, FirmMail mail, IWebHostEnvironment env)
    {
        _users = users;
        _signIn = signIn;
        _directory = directory;
        _tenant = tenant;
        _desk = desk;
        _mail = mail;
        _env = env;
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
        var openInvite = !_tenant.IsMember && await _desk.HasOpenInviteAsync(user.Email ?? "");
        if (!_tenant.IsMember && !openInvite)
        {
            ModelState.AddModelError(string.Empty, "wrong");
            return Page();
        }

        if (_tenant.Role == FirmRole.Applicant || openInvite)
            return await EmailCode(slug, user);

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
        return RedirectToPage("Desk", new { slug });
    }

    private async Task<IActionResult> EmailCode(string slug, AppUser user)
    {
        var issued = await _desk.BeginSignInCodeAsync(user.Id);
        if (issued.Error is not null || issued.Code is null)
        {
            ModelState.AddModelError(string.Empty, "wrong");
            return Page();
        }

        Response.Cookies.Append("wicket-email-code", user.Id.ToString(), new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            MaxAge = TimeSpan.FromMinutes(15)
        });
        if (_env.IsDevelopment())
            TempData["sign-code"] = issued.Code;
        try
        {
            await _mail.SendSignInCodeAsync(user.Email!, _tenant.Name, issued.Code, _tenant.ContactEmail);
        }
        catch (Exception ex)
        {
            TempData["sign-error"] = "The code could not be emailed. " + ex.Message;
        }

        return RedirectToPage("Code", new { slug });
    }
}
