using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class DeskModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IEntitlementGate _gate;
    private readonly CaseDesk _desk;
    private readonly IClientBook _clients;

    public DeskModel(TenantContext tenant, IEntitlementGate gate, CaseDesk desk, IClientBook clients)
    {
        _tenant = tenant;
        _gate = gate;
        _desk = desk;
        _clients = clients;
    }

    public string Slug => _tenant.Slug;
    public string FirmName => _tenant.Name;
    public bool Intake { get; private set; }
    public bool Forms { get; private set; }
    public bool Crm { get; private set; }
    public IReadOnlyList<CaseCard> Files { get; private set; } = Array.Empty<CaseCard>();
    public int ClientCount { get; private set; }

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Intake = await _gate.IsEnabledAsync(ProductId.Intake);
        Forms = await _gate.IsEnabledAsync(ProductId.Forms);
        Crm = await _gate.IsEnabledAsync(ProductId.Crm);
        if (Intake)
        {
            var cards = await _desk.ListFirmAsync();
            Files = cards
                .Select((card, index) => (card, index))
                .OrderBy(item => StaffGuide.Rank(item.card.Phase))
                .ThenBy(item => item.index)
                .Select(item => item.card)
                .ToArray();
        }

        if (Crm)
            ClientCount = (await _clients.ListAsync()).Count;
        return Page();
    }
}
