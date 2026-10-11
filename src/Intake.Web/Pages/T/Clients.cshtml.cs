using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Crm)]
public class ClientsModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IClientBook _clients;

    public ClientsModel(TenantContext tenant, IClientBook clients)
    {
        _tenant = tenant;
        _clients = clients;
    }

    public string Slug => _tenant.Slug;
    public IReadOnlyList<ClientCard> Clients { get; private set; } = Array.Empty<ClientCard>();

    public async Task<IActionResult> OnGet()
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Clients = await _clients.ListAsync();
        return Page();
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
}
