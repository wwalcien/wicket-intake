using Intake.Application.Brand;
using Intake.Domain.Brand;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class BrandEditor : IBrandEditor
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;

    public BrandEditor(AppDbContext db, TenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<BrandInput> GetAsync(CancellationToken cancellationToken = default)
    {
        if (_tenant.TenantId is not Guid id)
            throw new DeskDeniedException();
        var row = await _db.Tenants.AsNoTracking().FirstAsync(item => item.Id == id, cancellationToken);
        return new BrandInput(
            row.PrimaryColor,
            row.AccentColor,
            row.LogoPath,
            row.ContactEmail,
            row.ContactPhone,
            row.RepName,
            row.RepMembershipId,
            row.RepBody,
            row.RepEmail,
            row.RepPhone,
            row.RepFee);
    }

    public async Task<string?> UpdateAsync(BrandInput input, CancellationToken cancellationToken = default)
    {
        if (_tenant.Role is not (Intake.Rules.FirmRole.FirmAdmin or Intake.Rules.FirmRole.Professional) || _tenant.TenantId is not Guid id)
            throw new DeskDeniedException();
        var primary = (input.PrimaryColor ?? "").Trim();
        var accent = (input.AccentColor ?? "").Trim();
        if (!SiteBrand.IsHex(primary) || !SiteBrand.IsHex(accent))
            return "Enter colors as #RRGGBB.";
        var row = await _db.Tenants.FirstAsync(item => item.Id == id, cancellationToken);
        row.PrimaryColor = primary;
        row.AccentColor = accent;
        row.LogoPath = Trim(input.LogoPath, 200);
        row.ContactEmail = Trim(input.ContactEmail, 200);
        row.ContactPhone = Trim(input.ContactPhone, 40);
        row.RepName = Trim(input.RepName, 200);
        row.RepMembershipId = Trim(input.RepMembershipId, 80);
        row.RepBody = Trim(input.RepBody, 80);
        row.RepEmail = Trim(input.RepEmail, 200);
        row.RepPhone = Trim(input.RepPhone, 40);
        row.RepFee = Trim(input.RepFee, 20);
        await _db.SaveChangesAsync(cancellationToken);
        _tenant.BindMember(row, _tenant.UserId!.Value, _tenant.Role.Value);
        return null;
    }

    private static string Trim(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max];
    }
}
