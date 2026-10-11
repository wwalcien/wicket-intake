using Intake.Application.Brand;
using Intake.Data;
using Intake.Domain.Brand;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class BrandModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IBrandEditor _brand;

    public BrandModel(TenantContext tenant, IBrandEditor brand)
    {
        _tenant = tenant;
        _brand = brand;
    }

    public string FirmName => _tenant.Name;
    public string Primary => SiteBrand.IsHex(_tenant.PrimaryColor) ? _tenant.PrimaryColor : "#1C1915";
    public string Accent => SiteBrand.IsHex(_tenant.AccentColor) ? _tenant.AccentColor : "#8A5A44";
    public BrandInput Brand { get; private set; } = new("#1C1915", "#8A5A44", "", "", "", "", "", "", "", "", "");
    public string? Error { get; private set; }
    public bool Saved { get; private set; }

    public async Task<IActionResult> OnGet()
    {
        if (!Editor())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Brand = await _brand.GetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPost(string primaryColor, string accentColor, string logoPath, string contactEmail, string contactPhone, string repName, string repMembershipId, string repBody, string repEmail, string repPhone, string repFee)
    {
        if (!Editor())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        var input = new BrandInput(primaryColor, accentColor, logoPath, contactEmail, contactPhone, repName, repMembershipId, repBody, repEmail, repPhone, repFee);
        Error = await _brand.UpdateAsync(input);
        Saved = Error is null;
        Brand = await _brand.GetAsync();
        return Page();
    }

    private bool Editor() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin;
}
