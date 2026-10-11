using Intake.Application.Tenancy;
using Intake.Domain.Brand;
using Intake.Domain.Products;
using Intake.Domain.Tenancy;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class FirmProvisioningService : IFirmProvisioning
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly UserManager<AppUser> _users;

    public FirmProvisioningService(AppDbContext db, TenantContext tenant, UserManager<AppUser> users)
    {
        _db = db;
        _tenant = tenant;
        _users = users;
    }

    public async Task<IReadOnlyList<FirmListItem>?> ListAsync(Guid actorId, CancellationToken cancellationToken = default)
    {
        if (!await Platform(actorId))
            return null;
        var firms = await _db.Tenants.AsNoTracking()
            .Where(item => item.Type == TenantKind.Firm)
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);
        var products = await _db.FirmProducts.IgnoreQueryFilters().AsNoTracking().ToListAsync(cancellationToken);
        return firms.Select(firm =>
        {
            var rows = products.Where(item => item.TenantId == firm.Id).ToList();
            return new FirmListItem(
                firm.Id,
                firm.Name,
                firm.Slug,
                firm.SubscriptionStatus,
                On(rows, ProductId.Intake),
                On(rows, ProductId.Forms),
                On(rows, ProductId.Crm));
        }).ToArray();
    }

    public async Task<FirmDetail?> GetAsync(Guid actorId, Guid firmId, CancellationToken cancellationToken = default)
    {
        if (!await Platform(actorId))
            return null;
        var firm = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(item => item.Id == firmId && item.Type == TenantKind.Firm, cancellationToken);
        if (firm is null)
            return null;
        var rows = await _db.FirmProducts.IgnoreQueryFilters().AsNoTracking().Where(item => item.TenantId == firmId).ToListAsync(cancellationToken);
        var host = await _db.TenantDomains.AsNoTracking()
            .Where(item => item.TenantId == firmId && item.IsPrimary)
            .Select(item => item.Host)
            .FirstOrDefaultAsync(cancellationToken);
        return new FirmDetail(
            firm.Id,
            firm.Name,
            firm.Slug,
            firm.SubscriptionStatus,
            firm.DataKey,
            host ?? firm.Slug + ".localhost",
            firm.ContactEmail,
            firm.ContactPhone,
            firm.PrimaryColor,
            firm.AccentColor,
            On(rows, ProductId.Intake),
            On(rows, ProductId.Forms),
            On(rows, ProductId.Crm));
    }

    public async Task<(string? Error, Guid? Id)> CreateAsync(Guid actorId, FirmWrite input, CancellationToken cancellationToken = default)
    {
        if (!await Platform(actorId))
            return ("Only a platform admin can create a firm.", null);
        var built = await Build(input, null, cancellationToken);
        if (built.Error is not null || built.Slug is null)
            return (built.Error, null);
        var keys = await _db.Tenants.AsNoTracking()
            .Where(item => item.ParentTenantId == WellKnownTenants.PlatformId)
            .Select(item => item.DataKey)
            .ToListAsync(cancellationToken);
        var id = Guid.NewGuid();
        var firm = new TenantRecord
        {
            Id = id,
            Type = TenantKind.Firm,
            ParentTenantId = WellKnownTenants.PlatformId,
            DataKey = DataKey.Child(DataKey.Platform, DataKey.NextChild(keys, DataKey.Platform)),
            Slug = built.Slug,
            Name = built.Name!,
            PrimaryColor = built.Primary!,
            AccentColor = built.Accent!,
            ContactEmail = built.Email!,
            ContactPhone = built.Phone!,
            DataRegion = "CanadaCentral",
            SubscriptionStatus = "Active",
            PolicyVersion = "2026-10",
            RepresentsApplicants = true
        };
        _db.Tenants.Add(firm);
        _db.TenantDomains.Add(new TenantDomainRecord
        {
            Id = Guid.NewGuid(),
            TenantId = id,
            Host = built.Slug + ".localhost",
            IsPrimary = true
        });
        await _db.SaveChangesAsync(cancellationToken);
        try
        {
            await SetProducts(id, input.Intake, input.Forms, input.Crm, cancellationToken);
        }
        finally
        {
            _tenant.Clear();
        }

        return (null, id);
    }

    public async Task<string?> UpdateAsync(Guid actorId, Guid firmId, FirmWrite input, CancellationToken cancellationToken = default)
    {
        if (!await Platform(actorId))
            return "Only a platform admin can edit a firm.";
        var firm = await _db.Tenants.FirstOrDefaultAsync(item => item.Id == firmId && item.Type == TenantKind.Firm, cancellationToken);
        if (firm is null)
            return "That firm was not found.";
        var built = await Build(input, firmId, cancellationToken);
        if (built.Error is not null || built.Slug is null)
            return built.Error;
        firm.Name = built.Name!;
        firm.Slug = built.Slug;
        firm.ContactEmail = built.Email!;
        firm.ContactPhone = built.Phone!;
        firm.PrimaryColor = built.Primary!;
        firm.AccentColor = built.Accent!;
        firm.SubscriptionStatus = input.Suspended ? "Suspended" : "Active";
        var host = await _db.TenantDomains.FirstOrDefaultAsync(item => item.TenantId == firmId && item.IsPrimary, cancellationToken);
        if (host is null)
        {
            _db.TenantDomains.Add(new TenantDomainRecord
            {
                Id = Guid.NewGuid(),
                TenantId = firmId,
                Host = built.Slug + ".localhost",
                IsPrimary = true
            });
        }
        else if (host.Host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            host.Host = built.Slug + ".localhost";
        }

        await _db.SaveChangesAsync(cancellationToken);
        try
        {
            await SetProducts(firmId, input.Intake, input.Forms, input.Crm, cancellationToken);
        }
        finally
        {
            _tenant.Clear();
        }

        return null;
    }

    public async Task<string?> AssignAdminAsync(Guid actorId, Guid firmId, string email, string displayName, string password, CancellationToken cancellationToken = default)
    {
        if (!await Platform(actorId))
            return "Only a platform admin can assign a firm admin.";
        var firm = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(item => item.Id == firmId && item.Type == TenantKind.Firm, cancellationToken);
        if (firm is null)
            return "That firm was not found.";
        var address = (email ?? "").Trim();
        var name = (displayName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            return "Enter the admin's name.";
        if (!address.Contains('@'))
            return "Enter an email address.";
        var user = await _users.FindByEmailAsync(address);
        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(password))
                return "Enter a password for the new admin.";
            user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = address,
                Email = address,
                EmailConfirmed = true,
                DisplayName = name
            };
            var created = await _users.CreateAsync(user, password);
            if (!created.Succeeded)
                return string.Join(" ", created.Errors.Select(error => error.Description));
        }
        else if (user.IsPlatformAdmin)
        {
            return "That account is a platform admin.";
        }
        else if (!string.Equals(user.DisplayName, name, StringComparison.Ordinal))
        {
            user.DisplayName = name;
            await _users.UpdateAsync(user);
        }

        try
        {
            _tenant.BindForQuery(firmId, true, FirmRole.FirmAdmin, user.Id);
            var member = await _db.Memberships.FirstOrDefaultAsync(item => item.UserId == user.Id, cancellationToken);
            if (member is null)
            {
                _db.Memberships.Add(new MembershipRecord
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Role = FirmRole.FirmAdmin
                });
            }
            else
            {
                member.Role = FirmRole.FirmAdmin;
            }

            await _db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _tenant.Clear();
        }

        return null;
    }

    private async Task SetProducts(Guid firmId, bool intake, bool forms, bool crm, CancellationToken cancellationToken)
    {
        _tenant.BindForQuery(firmId, true, FirmRole.FirmAdmin, Guid.Empty);
        await Set(ProductId.Intake, intake, cancellationToken);
        await Set(ProductId.Forms, forms, cancellationToken);
        await Set(ProductId.Crm, crm, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task Set(ProductId product, bool enabled, CancellationToken cancellationToken)
    {
        var row = await _db.FirmProducts.FirstOrDefaultAsync(item => item.Product == product, cancellationToken);
        if (row is null)
        {
            _db.FirmProducts.Add(new FirmProductRecord
            {
                Id = Guid.NewGuid(),
                Product = product,
                Enabled = enabled
            });
            return;
        }

        row.Enabled = enabled;
    }

    private async Task<(string? Error, string? Slug, string? Name, string? Email, string? Phone, string? Primary, string? Accent)> Build(FirmWrite input, Guid? exceptId, CancellationToken cancellationToken)
    {
        var name = (input.Name ?? "").Trim();
        var slug = FirmSlug.Normalize(input.Slug);
        if (name.Length < 2)
            return ("Enter the firm name.", null, null, null, null, null, null);
        if (slug is null)
            return ("Use a short slug: letters, numbers, and hyphens.", null, null, null, null, null, null);
        var taken = await _db.Tenants.AnyAsync(item => item.Slug == slug && item.Id != exceptId, cancellationToken);
        if (taken)
            return ("That slug is already in use.", null, null, null, null, null, null);
        var primary = string.IsNullOrWhiteSpace(input.PrimaryColor) ? "#1C1915" : input.PrimaryColor.Trim();
        var accent = string.IsNullOrWhiteSpace(input.AccentColor) ? "#8A5A44" : input.AccentColor.Trim();
        if (!SiteBrand.IsHex(primary) || !SiteBrand.IsHex(accent))
            return ("Enter colors as #RRGGBB.", null, null, null, null, null, null);
        var email = (input.ContactEmail ?? "").Trim();
        var phone = (input.ContactPhone ?? "").Trim();
        if (email.Length > 200)
            email = email[..200];
        if (phone.Length > 40)
            phone = phone[..40];
        if (name.Length > 200)
            name = name[..200];
        return (null, slug, name, email, phone, primary, accent);
    }

    private async Task<bool> Platform(Guid actorId)
    {
        var user = await _users.FindByIdAsync(actorId.ToString());
        return user?.IsPlatformAdmin == true;
    }

    private static bool On(IReadOnlyList<FirmProductRecord> rows, ProductId product)
    {
        if (rows.Count == 0)
            return product == ProductId.Intake;
        return rows.Any(row => row.Product == product && row.Enabled);
    }
}
