using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class LandingModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IEntitlementGate _gate;

    public LandingModel(TenantContext tenant, IEntitlementGate gate)
    {
        _tenant = tenant;
        _gate = gate;
    }

    public string Slug => _tenant.Slug;
    public string FirmName => _tenant.Name;
    public string ContactEmail => _tenant.ContactEmail;
    public string ContactPhone => _tenant.ContactPhone;
    public string Region => _tenant.DataRegion;
    public bool IsApplicant => _tenant.Role == FirmRole.Applicant;
    public bool IsStaff => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
    public bool IntakeOpen { get; private set; }

    public async Task OnGet()
    {
        IntakeOpen = await _gate.IsEnabledAsync(ProductId.Intake);
    }
}
