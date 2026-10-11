using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class StartModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly SignInManager<AppUser> _signIn;
    private readonly FirmMail _mail;
    private readonly IWebHostEnvironment _env;

    public StartModel(TenantContext tenant, CaseDesk desk, SignInManager<AppUser> signIn, FirmMail mail, IWebHostEnvironment env)
    {
        _tenant = tenant;
        _desk = desk;
        _signIn = signIn;
        _mail = mail;
        _env = env;
    }

    public string Region => _tenant.DataRegion;
    public string Policy => "Provisional wording. A licensed professional must verify the questions before anyone relies on them. Policy " + _tenant.PolicyVersion + ".";
    public string? Error { get; private set; }
    public bool NeedsCode { get; private set; }
    public string? DemoCode { get; private set; }
    public string? Token { get; private set; }
    public string Email { get; private set; } = "";

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPost(string slug, string displayName, string email, string password, string program, string? consent)
    {
        Email = email ?? "";
        var result = await _desk.BeginStartAsync(Email, displayName ?? "", password ?? "", program ?? "", consent == "true");
        if (result.Error is not null || result.Token is null || result.Code is null)
        {
            Error = result.Error ?? "The file could not be started.";
            return Page();
        }

        Token = result.Token;
        NeedsCode = true;
        if (_env.IsDevelopment())
            DemoCode = result.Code;
        try
        {
            await _mail.SendCodeAsync(Email, _tenant.Name, result.Code, _tenant.ContactEmail);
        }
        catch (Exception ex)
        {
            Error = "The code could not be emailed. " + ex.Message;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostConfirm(string slug, string token, string code)
    {
        Token = token;
        NeedsCode = true;
        var result = await _desk.ConfirmJoinAsync(token, code);
        if (result.Error is not null || result.UserId is null || result.CaseId is null)
        {
            Error = result.Error ?? "The code could not be confirmed.";
            return Page();
        }

        var user = await _signIn.UserManager.FindByIdAsync(result.UserId.Value.ToString());
        if (user is not null)
        {
            Email = user.Email ?? "";
            await _signIn.SignInAsync(user, isPersistent: false);
        }

        return RedirectToPage("Form", new { slug, id = result.CaseId });
    }

    public async Task<IActionResult> OnPostResend(string token, string email)
    {
        Token = token;
        Email = email ?? "";
        NeedsCode = true;
        var result = await _desk.ResendCodeAsync(token);
        if (result.Error is not null || result.Code is null)
        {
            Error = result.Error ?? "The code could not be sent.";
            return Page();
        }

        if (_env.IsDevelopment())
            DemoCode = result.Code;
        try
        {
            await _mail.SendCodeAsync(Email, _tenant.Name, result.Code, _tenant.ContactEmail);
        }
        catch (Exception ex)
        {
            Error = "The code could not be emailed. " + ex.Message;
        }

        return Page();
    }
}
