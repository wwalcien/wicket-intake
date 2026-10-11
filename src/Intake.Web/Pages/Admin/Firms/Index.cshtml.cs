using Intake.Application.Tenancy;
using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.Admin.Firms;

public class IndexModel : PageModel
{
    private readonly IFirmProvisioning _firms;
    private readonly UserManager<AppUser> _users;

    public IndexModel(IFirmProvisioning firms, UserManager<AppUser> users)
    {
        _firms = firms;
        _users = users;
    }

    public IReadOnlyList<FirmListItem> Firms { get; private set; } = Array.Empty<FirmListItem>();

    public async Task<IActionResult> OnGet()
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        Firms = await _firms.ListAsync(actor.Id) ?? Array.Empty<FirmListItem>();
        return Page();
    }

    private async Task<AppUser?> Actor()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true ? user : null;
    }
}
