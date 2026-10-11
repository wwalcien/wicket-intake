using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Intake.Tests;

public class TenancyTests
{
    [Fact]
    public async Task A_firm_cannot_read_another_firms_case_and_a_public_visit_reads_none()
    {
        await using var box = await SqlBox.Open();
        var northline = Guid.NewGuid();
        var harbour = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        box.Tenant.BindForQuery(northline, true, FirmRole.Professional, Guid.NewGuid());
        box.Db.Tenants.Add(new TenantRecord { Id = northline, Slug = "n", Name = "N", SubscriptionStatus = "Active" });
        box.Db.Tenants.Add(new TenantRecord { Id = harbour, Slug = "h", Name = "H", SubscriptionStatus = "Active" });
        box.Db.Cases.Add(new CaseRecord
        {
            Id = caseId,
            Program = "visitor",
            ReleaseHash = "abc",
            Phase = CasePhase.Draft,
            ApplicantUserId = Guid.NewGuid(),
            ApplicantName = "Mei",
            ApplicantEmail = "mei@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();

        box.Tenant.BindForQuery(harbour, true, FirmRole.Professional, Guid.NewGuid());
        Assert.Empty(await box.Db.Cases.ToListAsync());

        box.Tenant.BindForQuery(northline, true, FirmRole.Professional, Guid.NewGuid());
        var own = await box.Db.Cases.SingleAsync();
        Assert.Equal(caseId, own.Id);
        Assert.Equal("Mei", own.ApplicantName);

        box.Tenant.BindForQuery(northline, false);
        Assert.Empty(await box.Db.Cases.ToListAsync());
    }

    [Fact]
    public async Task Review_logs_a_cited_suggestion_and_stays_quiet_when_the_firm_has_it_off()
    {
        await using var box = await SqlBox.Open();
        var json = """
        {
          "jurisdiction": "CA",
          "label": "test",
          "provisional": true,
          "disclaimer": "test",
          "questions": [
            {"key": "passport.expiry_date", "kind": "date", "prompt": "Expiry"}
          ],
          "forms": [
            {
              "code": "IMM5257",
              "program": "visitor",
              "title": "Visitor",
              "questions": [
                {"key": "passport.expiry_date", "section": "Passport", "sectionOrder": 1, "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Expiry", "csvColumn": "expiry", "pdfField": "PassportExpiry"}
              ],
              "documents": []
            }
          ]
        }
        """;
        var hash = ReleaseCodec.Hash(json);
        box.Db.Releases.Add(new ReleaseRecord { Hash = hash, Json = json, PublishedAt = DateTimeOffset.UtcNow });
        var firm = Guid.NewGuid();
        var quiet = Guid.NewGuid();
        var user = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        box.Db.Tenants.Add(new TenantRecord { Id = firm, Slug = "on", Name = "On", AiReviewEnabled = true, SubscriptionStatus = "Active", PolicyVersion = "t" });
        box.Db.Tenants.Add(new TenantRecord { Id = quiet, Slug = "off", Name = "Off", AiReviewEnabled = false, SubscriptionStatus = "Active", PolicyVersion = "t" });
        await box.Db.SaveChangesAsync();

        var on = box.Db.Tenants.Single(item => item.Id == firm);
        box.Tenant.BindMember(on, user, FirmRole.Professional);
        box.Db.Cases.Add(new CaseRecord
        {
            Id = caseId,
            Program = "visitor",
            ReleaseHash = hash,
            Phase = CasePhase.Submitted,
            ApplicantUserId = Guid.NewGuid(),
            ApplicantName = "Mei",
            ApplicantEmail = "mei@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        box.Db.Answers.Add(new AnswerRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            Key = "passport.expiry_date",
            Value = "2020-01-01",
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();

        var outcome = await box.Desk.ReviewAsync(caseId);
        Assert.True(outcome.Ran);
        Assert.Contains(outcome.Suggestions, suggestion => suggestion.Citations.Any(citation => citation.Key == "passport.expiry_date" && citation.Source == "answer"));
        var run = await box.Db.AiRuns.SingleAsync();
        Assert.Equal(new FakeCaseReviewer().PromptVersion, run.PromptVersion);
        Assert.Equal("fake-rules-1", run.Model);
        var rebuilt = await box.Desk.RebuildPacketAsync(caseId);
        Assert.NotNull(rebuilt);
        Assert.Equal(ReviewRules.Hash(rebuilt.Packet), run.InputsHash);
        Assert.Contains("passport.expiry_date", run.OutputJson);

        var off = box.Db.Tenants.Single(item => item.Id == quiet);
        box.Tenant.BindMember(off, user, FirmRole.Professional);
        var quietCase = Guid.NewGuid();
        box.Db.Cases.Add(new CaseRecord
        {
            Id = quietCase,
            Program = "visitor",
            ReleaseHash = hash,
            Phase = CasePhase.Submitted,
            ApplicantUserId = Guid.NewGuid(),
            ApplicantName = "Leo",
            ApplicantEmail = "leo@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();
        var skipped = await box.Desk.ReviewAsync(quietCase);
        Assert.False(skipped.Ran);
        Assert.Equal("Automated review is off for this firm.", skipped.Message);
        box.Tenant.BindMember(off, user, FirmRole.Professional);
        Assert.Empty(await box.Db.AiRuns.ToListAsync());
    }
}

public sealed class SqlBox : IAsyncDisposable
{
    public TenantContext Tenant { get; }
    public AppDbContext Db { get; }
    public CaseDesk Desk { get; }
    public UserManager<AppUser> Users { get; }
    public MemoryBlobStore Blobs { get; }
    private readonly string _name;
    private readonly string _password;
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;

    private SqlBox(string name, string password, ServiceProvider services, IServiceScope scope, TenantContext tenant, AppDbContext db, CaseDesk desk, UserManager<AppUser> users, MemoryBlobStore blobs)
    {
        _name = name;
        _password = password;
        _services = services;
        _scope = scope;
        Tenant = tenant;
        Db = db;
        Desk = desk;
        Users = users;
        Blobs = blobs;
    }

    public static Task<SqlBox> Open() => Open(null);

    public static async Task<SqlBox> Open(IDocumentVision? vision)
    {
        var password = Environment.GetEnvironmentVariable("INTAKE_SA_PASSWORD") ?? "DevOnly_ChangeMe_1a";
        var name = "intake_" + Guid.NewGuid().ToString("N");
        var master = "Server=127.0.0.1,14333;Database=master;User Id=sa;Password=" + password + ";TrustServerCertificate=True;Encrypt=True";
        await using (var connection = new Microsoft.Data.SqlClient.SqlConnection(master))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE DATABASE [" + name + "]";
            await command.ExecuteNonQueryAsync();
        }

        var cs = "Server=127.0.0.1,14333;Database=" + name + ";User Id=sa;Password=" + password + ";TrustServerCertificate=True;Encrypt=True";
        var tenant = new TenantContext();
        var services = new ServiceCollection();
        services.AddSingleton(tenant);
        services.AddLogging();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(cs));
        services.AddIdentity<AppUser, IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>();
        var blobs = new MemoryBlobStore();
        services.AddSingleton<IBlobStore>(blobs);
        services.AddSingleton<ICaseReviewer>(new FakeCaseReviewer());
        services.AddSingleton<IDocumentVision>(vision ?? new NoDocumentVision());
        services.AddScoped<EntitlementService>();
        services.AddScoped<Intake.Application.Products.IEntitlementGate>(provider => provider.GetRequiredService<EntitlementService>());
        services.AddScoped<CaseDesk>();
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var desk = scope.ServiceProvider.GetRequiredService<CaseDesk>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return new SqlBox(name, password, provider, scope, tenant, db, desk, users, blobs);
    }

    public async ValueTask DisposeAsync()
    {
        _scope.Dispose();
        await _services.DisposeAsync();
        var master = "Server=127.0.0.1,14333;Database=master;User Id=sa;Password=" + _password + ";TrustServerCertificate=True;Encrypt=True";
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(master);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "ALTER DATABASE [" + _name + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + _name + "]";
        await command.ExecuteNonQueryAsync();
    }
}
