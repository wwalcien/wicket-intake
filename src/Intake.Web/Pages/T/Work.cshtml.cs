using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Intake.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class WorkModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly IEntitlementGate _gate;

    public WorkModel(TenantContext tenant, CaseDesk desk, IEntitlementGate gate)
    {
        _tenant = tenant;
        _desk = desk;
        _gate = gate;
    }

    public string Slug => _tenant.Slug;
    public bool Crm { get; private set; }
    public IReadOnlyList<CaseCard> Cards { get; private set; } = Array.Empty<CaseCard>();
    public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Crm = await _gate.IsEnabledAsync(ProductId.Crm);
        var cards = await _desk.ListFirmAsync();
        Cards = cards
            .Select((card, index) => (card, index))
            .OrderBy(item => StaffGuide.Rank(item.card.Phase))
            .ThenBy(item => item.index)
            .Select(item => item.card)
            .ToArray();
        Counts = new[] { "Submitted", "ChangesRequested", "Draft", "Accepted" }
            .ToDictionary(phase => phase, phase => Cards.Count(card => card.Phase == phase));
        return Page();
    }
}
