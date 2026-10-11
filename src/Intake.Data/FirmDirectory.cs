using Intake.Domain.Tenancy;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed record StaffRow(string Name, string Email, string Role);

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
        if (tenant is null || tenant.Type == TenantKind.Platform)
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

    public async Task<IReadOnlyList<StaffRow>> StaffAsync(CancellationToken cancellationToken = default)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return Array.Empty<StaffRow>();
        var members = await _db.Memberships.AsNoTracking()
            .Where(item => item.Role != FirmRole.Applicant)
            .ToListAsync(cancellationToken);
        var ids = members.Select(item => item.UserId).ToList();
        var people = await _db.Users.AsNoTracking().Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken);
        return members
            .Select(item =>
            {
                var user = people.FirstOrDefault(person => person.Id == item.UserId);
                return new StaffRow(user?.DisplayName ?? "", user?.Email ?? "", item.Role.ToString());
            })
            .OrderBy(item => item.Name)
            .ToArray();
    }
}
