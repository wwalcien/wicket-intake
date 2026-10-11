using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Forms)]
public class PacksModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly IEntitlementGate _gate;

    public PacksModel(TenantContext tenant, CaseDesk desk, IEntitlementGate gate)
    {
        _tenant = tenant;
        _desk = desk;
        _gate = gate;
    }

    public string Slug => _tenant.Slug;
    public bool Crm { get; private set; }
    public IReadOnlyList<CaseCard> Cards { get; private set; } = Array.Empty<CaseCard>();

    public async Task<IActionResult> OnGet()
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Crm = await _gate.IsEnabledAsync(ProductId.Crm);
        Cards = await _desk.ListFirmAsync();
        return Page();
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
}
