using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class FirmDirectory
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;

    public FirmDirectory(AppDbContext db, TenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<bool> OpenAsync(string slug, Guid? userId, CancellationToken cancellationToken = default)
    {
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(item => item.Slug == slug, cancellationToken);
        if (tenant is null)
            return false;
        if (userId is null)
        {
            _tenant.BindPublic(tenant);
            return true;
        }

        var member = await _db.Memberships.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(item => item.TenantId == tenant.Id && item.UserId == userId.Value, cancellationToken);
        if (member is null)
            _tenant.BindPublic(tenant);
        else
            _tenant.BindMember(tenant, userId.Value, member.Role);
        return true;
    }
}
