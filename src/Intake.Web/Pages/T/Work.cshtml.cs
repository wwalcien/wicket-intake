using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class WorkModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public WorkModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public string Slug => _tenant.Slug;
    public IReadOnlyList<CaseCard> Cards { get; private set; } = Array.Empty<CaseCard>();
    public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Cards = await _desk.ListFirmAsync();
        Counts = new[] { "Draft", "Submitted", "ChangesRequested", "Accepted" }
            .ToDictionary(phase => phase, phase => Cards.Count(card => card.Phase == phase));
        return Page();
    }
}
