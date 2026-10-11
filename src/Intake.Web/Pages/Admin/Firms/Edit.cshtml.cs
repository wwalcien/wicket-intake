using Intake.Application.Tenancy;
using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.Admin.Firms;

public class EditModel : PageModel
{
    private readonly IFirmProvisioning _firms;
    private readonly UserManager<AppUser> _users;

    public EditModel(IFirmProvisioning firms, UserManager<AppUser> users)
    {
        _firms = firms;
        _users = users;
    }

    public FirmDetail? Firm { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGet(Guid id)
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        Firm = await _firms.GetAsync(actor.Id, id);
        return Page();
    }

    public async Task<IActionResult> OnPost(Guid id, string name, string slug, string contactEmail, string contactPhone, string primaryColor, string accentColor, bool intake, bool forms, bool crm, bool suspended)
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        Error = await _firms.UpdateAsync(actor.Id, id, new FirmWrite(name, slug, contactEmail, contactPhone, primaryColor, accentColor, intake, forms, crm, suspended));
        Firm = await _firms.GetAsync(actor.Id, id);
        return Page();
    }

    private async Task<AppUser?> Actor()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true ? user : null;
    }
}
