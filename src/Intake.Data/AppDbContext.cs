using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>
{
    private readonly TenantContext _tenant;

    public AppDbContext(DbContextOptions<AppDbContext> options, TenantContext tenant) : base(options)
    {
        _tenant = tenant;
    }

    public DbSet<TenantRecord> Tenants => Set<TenantRecord>();
    public DbSet<MembershipRecord> Memberships => Set<MembershipRecord>();
    public DbSet<CaseRecord> Cases => Set<CaseRecord>();
    public DbSet<AnswerRecord> Answers => Set<AnswerRecord>();
    public DbSet<DocumentRecord> Documents => Set<DocumentRecord>();
    public DbSet<DocumentVersionRecord> DocumentVersions => Set<DocumentVersionRecord>();
    public DbSet<ChangeRequestRecord> ChangeRequests => Set<ChangeRequestRecord>();
    public DbSet<MessageRecord> Messages => Set<MessageRecord>();
    public DbSet<AiRunRecord> AiRuns => Set<AiRunRecord>();
    public DbSet<AccessEventRecord> AccessEvents => Set<AccessEventRecord>();
    public DbSet<ConsentRecord> Consents => Set<ConsentRecord>();
    public DbSet<InviteRecord> Invites => Set<InviteRecord>();
    public DbSet<ReleaseRecord> Releases => Set<ReleaseRecord>();
    public DbSet<WatchRecord> Watches => Set<WatchRecord>();
    public DbSet<NoticeRecord> Notices => Set<NoticeRecord>();
    public DbSet<DraftRecord> Drafts => Set<DraftRecord>();
    public DbSet<TenantDomainRecord> TenantDomains => Set<TenantDomainRecord>();
    public DbSet<FirmProductRecord> FirmProducts => Set<FirmProductRecord>();
    public DbSet<ClientRecord> Clients => Set<ClientRecord>();

    public Guid CaseTenantId => _tenant.CaseTenantId;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<TenantRecord>().HasIndex(t => t.Slug).IsUnique();
        builder.Entity<TenantRecord>().Property(t => t.Type).HasConversion<string>().HasMaxLength(16);
        builder.Entity<TenantRecord>().Property(t => t.DataKey).HasMaxLength(64);
        builder.Entity<TenantDomainRecord>().HasIndex(d => d.Host).IsUnique();
        builder.Entity<TenantDomainRecord>().Property(d => d.Host).HasMaxLength(255);
        builder.Entity<FirmProductRecord>().Property(p => p.Product).HasConversion<string>().HasMaxLength(16);
        builder.Entity<FirmProductRecord>().HasIndex(p => new { p.TenantId, p.Product }).IsUnique();
        builder.Entity<ClientRecord>().Property(c => c.Status).HasConversion<string>().HasMaxLength(16);
        builder.Entity<ClientRecord>().Property(c => c.DisplayName).HasMaxLength(200);
        builder.Entity<ClientRecord>().Property(c => c.Email).HasMaxLength(200);
        builder.Entity<ClientRecord>().Property(c => c.Phone).HasMaxLength(40);
        builder.Entity<ClientRecord>().HasIndex(c => new { c.TenantId, c.Email });
        builder.Entity<MembershipRecord>().HasIndex(m => new { m.TenantId, m.UserId }).IsUnique();
        builder.Entity<MembershipRecord>().Property(m => m.Role).HasConversion<string>().HasMaxLength(32);
        builder.Entity<CaseRecord>().Property(c => c.Phase).HasConversion<string>().HasMaxLength(32);
        builder.Entity<CaseRecord>().Property(c => c.FamilyForm).HasMaxLength(8).IsRequired();
        builder.Entity<InviteRecord>().Property(i => i.FamilyForm).HasMaxLength(8).IsRequired();
        builder.Entity<CaseRecord>().Property(c => c.CaseMode).HasMaxLength(20).IsRequired();
        builder.Entity<InviteRecord>().Property(i => i.CaseMode).HasMaxLength(20).IsRequired();
        builder.Entity<CaseRecord>().Property(c => c.ApplicationsJson).IsRequired();
        builder.Entity<CaseRecord>().Property(c => c.CarryNote).HasMaxLength(300);
        builder.Entity<InviteRecord>().Property(i => i.ApplicationsJson).IsRequired();
        builder.Entity<CaseRecord>().HasIndex(c => new { c.TenantId, c.Phase });
        builder.Entity<AnswerRecord>().HasIndex(a => new { a.CaseId, a.Key }).IsUnique();
        builder.Entity<AnswerRecord>().Property(a => a.Origin).HasMaxLength(20).IsRequired();
        builder.Entity<DraftRecord>().Property(d => d.DocumentKey).HasMaxLength(200);
        builder.Entity<DraftRecord>().Property(d => d.Status).HasMaxLength(20).IsRequired();
        builder.Entity<DraftRecord>().Property(d => d.Json).IsRequired();
        builder.Entity<DraftRecord>().HasIndex(d => new { d.CaseId, d.DocumentKey, d.Status });
        builder.Entity<DocumentRecord>().HasIndex(d => new { d.CaseId, d.RequirementKey }).IsUnique();
        builder.Entity<DocumentVersionRecord>().Property(v => v.RequirementKey).HasMaxLength(200);
        builder.Entity<DocumentVersionRecord>().Property(v => v.BlobName).HasMaxLength(400);
        builder.Entity<DocumentVersionRecord>().Property(v => v.DisplayName).HasMaxLength(200);
        builder.Entity<DocumentVersionRecord>().Property(v => v.ContentType).HasMaxLength(100);
        builder.Entity<DocumentVersionRecord>().Property(v => v.UploadedByName).HasMaxLength(200);
        builder.Entity<DocumentVersionRecord>().HasIndex(v => new { v.CaseId, v.RequirementKey });
        builder.Entity<InviteRecord>().Property(i => i.VerificationHash).HasMaxLength(128);
        builder.Entity<AppUser>().Property(u => u.EmailCodeHash).HasMaxLength(128);
        builder.Entity<InviteRecord>().HasIndex(i => i.Token).IsUnique();
        builder.Entity<ReleaseRecord>().HasKey(r => r.Hash);
        builder.Entity<WatchRecord>().HasIndex(w => w.Url).IsUnique();

        builder.Entity<MembershipRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<CaseRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<AnswerRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<DocumentRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<DocumentVersionRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<ChangeRequestRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<MessageRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<AiRunRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<AccessEventRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<ConsentRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<DraftRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<FirmProductRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        builder.Entity<ClientRecord>().HasQueryFilter(row => row.TenantId == CaseTenantId);
        // An invite is opened from the firm link before the person has a membership.
        // AcceptInvite always passes the firm id taken from that link.
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void Stamp()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;
            if (CaseTenantId == Guid.Empty)
                throw new InvalidOperationException("A firm membership is required before applicant data can be saved.");
            if (entry.State == EntityState.Added)
                entry.Entity.TenantId = CaseTenantId;
            else if (entry.Entity.TenantId != CaseTenantId)
                throw new InvalidOperationException("Applicant data cannot be moved between firms.");
        }
    }
}
