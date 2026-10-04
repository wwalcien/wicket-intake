using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class StartModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly SignInManager<AppUser> _signIn;
    private readonly UserManager<AppUser> _users;

    public StartModel(TenantContext tenant, CaseDesk desk, SignInManager<AppUser> signIn, UserManager<AppUser> users)
    {
        _tenant = tenant;
        _desk = desk;
        _signIn = signIn;
        _users = users;
    }

    public string Region => _tenant.DataRegion;
    public string Policy => "Provisional wording. A licensed professional must verify the questions before anyone relies on them. Policy " + _tenant.PolicyVersion + ".";
    public string? Error { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPost(string slug, string displayName, string email, string password, string program, string? consent)
    {
        var result = await _desk.StartAsync(email, displayName, password, program, consent == "true");
        if (result.Error is not null || result.UserId is null || result.CaseId is null)
        {
            Error = result.Error ?? "The file could not be started.";
            return Page();
        }

        var user = await _users.FindByIdAsync(result.UserId.Value.ToString());
        if (user is not null)
            await _signIn.SignInAsync(user, isPersistent: false);
        return RedirectToPage("Form", new { slug, id = result.CaseId });
    }
}
