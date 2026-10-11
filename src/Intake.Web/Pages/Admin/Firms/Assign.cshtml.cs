using Intake.Application.Tenancy;
using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.Admin.Firms;

public class AssignModel : PageModel
{
    private readonly IFirmProvisioning _firms;
    private readonly UserManager<AppUser> _users;

    public AssignModel(IFirmProvisioning firms, UserManager<AppUser> users)
    {
        _firms = firms;
        _users = users;
    }

    public Guid FirmId { get; private set; }
    public string? FirmName { get; private set; }
    public string? Error { get; private set; }
    public bool Saved { get; private set; }
    public string Email { get; private set; } = "";
    public string DisplayName { get; private set; } = "";

    public async Task<IActionResult> OnGet(Guid id)
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        FirmId = id;
        FirmName = (await _firms.GetAsync(actor.Id, id))?.Name;
        return Page();
    }

    public async Task<IActionResult> OnPost(Guid id, string email, string displayName, string password)
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        FirmId = id;
        Email = email;
        DisplayName = displayName;
        var firm = await _firms.GetAsync(actor.Id, id);
        FirmName = firm?.Name;
        if (firm is null)
            return Page();
        Error = await _firms.AssignAdminAsync(actor.Id, id, email, displayName, password);
        Saved = Error is null;
        return Page();
    }

    private async Task<AppUser?> Actor()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true ? user : null;
    }
}
