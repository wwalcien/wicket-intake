using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class InviteModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public InviteModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public string? Error { get; private set; }
    public string? Link { get; private set; }

    public IActionResult OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, string email, string program, string familyForm)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        var result = await _desk.InviteAsync(email, program, familyForm);
        if (result.Error is not null || result.Token is null)
        {
            Error = result.Error ?? "The invite could not be created.";
            return Page();
        }

        Link = $"{Request.Scheme}://{Request.Host}/t/{slug}/join/{result.Token}";
        return Page();
    }
}
