using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Crm)]
public class ClientNewModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IClientBook _clients;

    public ClientNewModel(TenantContext tenant, IClientBook clients)
    {
        _tenant = tenant;
        _clients = clients;
    }

    public string Slug => _tenant.Slug;
    public string? Error { get; private set; }
    public string DisplayName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string Notes { get; private set; } = "";

    public IActionResult OnGet()
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        return Page();
    }

    public async Task<IActionResult> OnPost(string displayName, string email, string phone, string status, string notes)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        DisplayName = displayName;
        Email = email;
        Phone = phone;
        Notes = notes;
        var created = await _clients.CreateAsync(new ClientInput(displayName, email, phone, status, notes));
        if (created.Error is not null || created.Id is null)
        {
            Error = created.Error ?? "The client was not saved.";
            return Page();
        }

        return Redirect($"/t/{_tenant.Slug}/clients/{created.Id}#invite");
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
}
