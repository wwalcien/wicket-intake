using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class MineModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public MineModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public string Slug => _tenant.Slug;
    public IReadOnlyList<CaseCard> Cards { get; private set; } = Array.Empty<CaseCard>();

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Cards = await _desk.ListMineAsync();
        return Page();
    }
}
