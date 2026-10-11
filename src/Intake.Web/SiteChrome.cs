using System.Security.Claims;
using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Brand;
using Intake.Domain.Tenancy;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;

namespace Intake.Web;

public sealed record ChromeModel(
    bool Platform,
    bool FirmStaff,
    string Name,
    string Slug,
    string Primary,
    string Accent,
    string LogoPath,
    bool Intake,
    bool Forms,
    bool Crm);

public sealed class SiteChrome
{
    private readonly TenantContext _tenant;
    private readonly IEntitlementGate _gate;
    private readonly UserManager<AppUser> _users;

    public SiteChrome(TenantContext tenant, IEntitlementGate gate, UserManager<AppUser> users)
    {
        _tenant = tenant;
        _gate = gate;
        _users = users;
    }

    public async Task<ChromeModel> LoadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var platform = false;
        if (principal.Identity?.IsAuthenticated == true)
        {
            var account = await _users.GetUserAsync(principal);
            platform = account?.IsPlatformAdmin == true;
        }

        var staff = _tenant.IsMember && _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
        var primary = SiteBrand.IsHex(_tenant.PrimaryColor) ? _tenant.PrimaryColor : "#171b22";
        var accent = SiteBrand.IsHex(_tenant.AccentColor) ? _tenant.AccentColor : "#e0a01a";
        return new ChromeModel(
            platform,
            staff,
            string.IsNullOrWhiteSpace(_tenant.Name) ? WellKnownTenants.PlatformName : _tenant.Name,
            _tenant.Slug,
            primary,
            accent,
            _tenant.LogoPath,
            staff && await _gate.IsEnabledAsync(ProductId.Intake, cancellationToken),
            staff && await _gate.IsEnabledAsync(ProductId.Forms, cancellationToken),
            staff && await _gate.IsEnabledAsync(ProductId.Crm, cancellationToken));
    }
}
