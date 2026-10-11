using Intake.Application.Tenancy;
using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.Admin.Firms;

public class CreateModel : PageModel
{
    private readonly IFirmProvisioning _firms;
    private readonly UserManager<AppUser> _users;

    public CreateModel(IFirmProvisioning firms, UserManager<AppUser> users)
    {
        _firms = firms;
        _users = users;
    }

    public string? Error { get; private set; }
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";
    public string ContactEmail { get; private set; } = "";
    public string ContactPhone { get; private set; } = "";
    public string PrimaryColor { get; private set; } = "#1C1915";
    public string AccentColor { get; private set; } = "#8A5A44";
    public bool Intake { get; private set; } = true;
    public bool Forms { get; private set; }
    public bool Crm { get; private set; }

    public async Task<IActionResult> OnGet()
    {
        if (await Actor() is null)
            return RedirectToPage("/Admin/Login");
        return Page();
    }

    public async Task<IActionResult> OnPost(string name, string slug, string contactEmail, string contactPhone, string primaryColor, string accentColor, bool intake, bool forms, bool crm)
    {
        var actor = await Actor();
        if (actor is null)
            return RedirectToPage("/Admin/Login");
        Name = name;
        Slug = slug;
        ContactEmail = contactEmail;
        ContactPhone = contactPhone;
        PrimaryColor = primaryColor;
        AccentColor = accentColor;
        Intake = intake;
        Forms = forms;
        Crm = crm;
        var created = await _firms.CreateAsync(actor.Id, new FirmWrite(name, slug, contactEmail, contactPhone, primaryColor, accentColor, intake, forms, crm, false));
        if (created.Error is not null || created.Id is null)
        {
            Error = created.Error ?? "The firm was not created.";
            return Page();
        }

        return RedirectToPage("Edit", new { id = created.Id });
    }

    private async Task<AppUser?> Actor()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true ? user : null;
    }
}
