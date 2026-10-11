using Intake.Application.Products;
using Intake.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class EntitlementService : IEntitlementGate
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;

    public EntitlementService(AppDbContext db, TenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public static string Missing(ProductId product) => product switch
    {
        ProductId.Intake => "Intake is not included for this firm.",
        ProductId.Forms => "Forms are not included for this firm.",
        ProductId.Crm => "CRM is not included for this firm.",
        _ => "That product is not included for this firm."
    };

    public async Task<bool> IsEnabledAsync(ProductId product, CancellationToken cancellationToken = default)
    {
        if (_tenant.TenantId is not Guid tenantId || tenantId == Guid.Empty)
            return false;
        var rows = await _db.FirmProducts.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.TenantId == tenantId)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return product == ProductId.Intake;
        return rows.Any(row => row.Product == product && row.Enabled);
    }
}
