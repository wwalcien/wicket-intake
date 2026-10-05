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
    public string Email { get; private set; } = "";
    public string FamilyForm { get; private set; } = FamilyForms.Standard;
    public IReadOnlyList<string> Codes { get; private set; } = Array.Empty<string>();

    public IActionResult OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        return Page();
    }

    public async Task<IActionResult> OnGetPreview(string[] codes, string familyForm)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return Unauthorized();
        var preview = await _desk.PreviewInviteAsync(codes ?? Array.Empty<string>(), familyForm);
        return new JsonResult(preview);
    }

    public async Task<IActionResult> OnPost(string slug, string email, string[] codes, string familyForm, bool acknowledgeWarnings)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        Email = email ?? "";
        FamilyForm = familyForm ?? FamilyForms.Standard;
        Codes = codes ?? Array.Empty<string>();
        var result = await _desk.InviteAsync(Email, Codes, FamilyForm, acknowledgeWarnings);
        if (result.Error is not null || result.Token is null)
        {
            Error = result.Error ?? "The invite could not be created.";
            return Page();
        }

        Link = $"{Request.Scheme}://{Request.Host}/t/{slug}/join/{result.Token}";
        return Page();
    }
}
