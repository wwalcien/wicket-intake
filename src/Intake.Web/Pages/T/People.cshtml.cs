using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class PeopleModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly FirmDirectory _directory;

    public PeopleModel(TenantContext tenant, FirmDirectory directory)
    {
        _tenant = tenant;
        _directory = directory;
    }

    public IReadOnlyList<Person> People { get; private set; } = Array.Empty<Person>();

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        var rows = await _directory.StaffAsync();
        People = rows.Select(row => new Person(row.Name, row.Email, Label(row.Role))).ToArray();
        return Page();
    }

    private static string Label(string role) => role switch
    {
        "FirmAdmin" => "Firm admin",
        "Professional" => "Professional",
        "Assistant" => "Assistant",
        _ => role
    };

    public sealed record Person(string Name, string Email, string RoleLabel);
}
