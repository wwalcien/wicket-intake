using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class LandingModel : PageModel
{
    private readonly TenantContext _tenant;

    public LandingModel(TenantContext tenant)
    {
        _tenant = tenant;
    }

    public string Slug => _tenant.Slug;
    public string FirmName => _tenant.Name;
    public string ContactEmail => _tenant.ContactEmail;
    public string ContactPhone => _tenant.ContactPhone;
    public string Region => _tenant.DataRegion;
    public bool IsApplicant => _tenant.Role == FirmRole.Applicant;
    public bool IsStaff => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;

    public void OnGet()
    {
    }
}
