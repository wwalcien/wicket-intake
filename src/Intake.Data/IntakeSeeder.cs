using Intake.Domain.Products;
using Intake.Domain.Tenancy;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intake.Data;

public static class DemoIds
{
    public static readonly Guid Northline = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid Harbour = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid Rita = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid Ada = Guid.Parse("44444444-4444-4444-4444-444444444444");
    public static readonly Guid Mei = Guid.Parse("55555555-5555-5555-5555-555555555555");
    public static readonly Guid Sam = Guid.Parse("66666666-6666-6666-6666-666666666666");
    public static readonly Guid Leo = Guid.Parse("77777777-7777-7777-7777-777777777777");
    public static readonly Guid VisitorCase = Guid.Parse("88888888-8888-8888-8888-888888888888");
    public static readonly Guid StudyCase = Guid.Parse("99999999-9999-9999-9999-999999999999");
    public static readonly Guid MultiCase = Guid.Parse("12121212-1212-1212-1212-121212121212");
    public static readonly Guid PathwayCase = Guid.Parse("13131313-1313-1313-1313-131313131313");
    public static readonly Guid MeiClient = Guid.Parse("15151515-1515-1515-1515-151515151515");
    public const string Password = "Northline-demo-1";
    public const string TotpSecret = "JBSWY3DPEHPK3PXP";
    public const string VisitorFormUrl = "https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5257.html";
    public const string StudyFormUrl = "https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm1294.html";
}

public static class IntakeSeeder
{
    public static async Task SeedAsync(IServiceProvider services, string cataloguePath, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var tenant = services.GetRequiredService<TenantContext>();
        if (await db.Tenants.AnyAsync(item => item.Slug == "northline", cancellationToken))
            return;

        var json = await File.ReadAllTextAsync(cataloguePath, cancellationToken);
        var release = ReleaseCodec.Parse(json);
        var hash = ReleaseCodec.Hash(json);
        db.Releases.Add(new ReleaseRecord { Hash = hash, Json = json, PublishedAt = DateTimeOffset.UtcNow });
        var northline = Firm(DemoIds.Northline, "northline", "Northline Immigration", "#0F3D3E", "#C4A574", "hello@northline.example", "+1 604 555 0142", true, "/brand/northline.svg");
        var harbour = Firm(DemoIds.Harbour, "harbour", "Harbour & Co.", "#1B2A4A", "#8C3A3A", "desk@harbour.example", "+61 2 5550 0142", false, "/brand/harbour.svg");
        harbour.DataRegion = "AustraliaEast";
        northline.RepresentsApplicants = true;
        northline.RepName = "Rita Chen";
        northline.RepMembershipId = "DEMO-R000";
        northline.RepBody = "CICC";
        northline.RepEmail = "rita@northline.example";
        northline.RepPhone = "+1 604 555 0148";
        northline.RepFee = "paid";
        harbour.RepresentsApplicants = true;
        harbour.RepName = "Leo Marsh";
        harbour.RepMembershipId = "DEMO-L000";
        harbour.RepBody = "CICC";
        harbour.RepEmail = "leo@harbour.example";
        harbour.RepPhone = "+61 2 5550 0190";
        harbour.RepFee = "unpaid";
        db.Tenants.AddRange(northline, harbour);
        await db.SaveChangesAsync(cancellationToken);

        await Staff(users, DemoIds.Ada, "ada@webern.example", "Ada Pell", platform: true);
        await Staff(users, DemoIds.Rita, "rita@northline.example", "Rita Chen", platform: false);
        await Staff(users, DemoIds.Sam, "sam@northline.example", "Sam Okonkwo", platform: false);
        await Staff(users, DemoIds.Leo, "leo@harbour.example", "Leo Marsh", platform: false);
        var mei = new AppUser
        {
            Id = DemoIds.Mei,
            UserName = "mei@northline.example",
            Email = "mei@northline.example",
            EmailConfirmed = true,
            DisplayName = "Mei Nguyen"
        };
        var created = await users.CreateAsync(mei, DemoIds.Password);
        if (!created.Succeeded)
            throw new InvalidOperationException(string.Join(" ", created.Errors.Select(error => error.Description)));

        tenant.BindMember(northline, DemoIds.Rita, FirmRole.Professional);
        db.Memberships.AddRange(
            Member(DemoIds.Rita, FirmRole.Professional),
            Member(DemoIds.Sam, FirmRole.FirmAdmin),
            Member(DemoIds.Mei, FirmRole.Applicant));
        db.Consents.Add(new ConsentRecord
        {
            Id = Guid.NewGuid(),
            UserId = DemoIds.Mei,
            Purpose = "intake",
            PolicyVersion = northline.PolicyVersion,
            At = DateTimeOffset.UtcNow
        });
        db.Cases.Add(Case(DemoIds.VisitorCase, "visitor", hash, CasePhase.Draft, "Mei Nguyen", "mei@northline.example", DateTimeOffset.UtcNow.AddDays(-2), FamilyForms.Package));
        db.Cases.Add(Case(DemoIds.StudyCase, "study", hash, CasePhase.ChangesRequested, "Mei Nguyen", "mei@northline.example", DateTimeOffset.UtcNow.AddDays(-1), FamilyForms.Standard));
        Answer(db, DemoIds.VisitorCase, "person.family_name", "Nguyen");
        Answer(db, DemoIds.VisitorCase, "person.given_names", "Mei");
        Answer(db, DemoIds.VisitorCase, "person.date_of_birth", "1992-03-14");
        Answer(db, DemoIds.VisitorCase, "person.citizenship", "Vietnam");
        Answer(db, DemoIds.VisitorCase, "person.marital_status", "single");
        Answer(db, DemoIds.VisitorCase, "visit.purpose", "tourism");
        Answer(db, DemoIds.StudyCase, "person.family_name", "Nguyen");
        Answer(db, DemoIds.StudyCase, "person.given_names", "Mei");
        Answer(db, DemoIds.StudyCase, "person.date_of_birth", "1992-03-14");
        Answer(db, DemoIds.StudyCase, "person.citizenship", "Vietnam");
        Answer(db, DemoIds.StudyCase, "address.country", "Vietnam");
        Answer(db, DemoIds.StudyCase, "person.marital_status", "single");
        Answer(db, DemoIds.StudyCase, "passport.expiry_date", "2020-01-01");
        Answer(db, DemoIds.StudyCase, "study.school_name", "Example College");
        Answer(db, DemoIds.StudyCase, "study.province", "ON");
        db.ChangeRequests.Add(new ChangeRequestRecord
        {
            Id = Guid.NewGuid(),
            CaseId = DemoIds.StudyCase,
            TargetKey = "study.dli_number",
            Note = "The letter of acceptance should show the DLI number. Add it here.",
            Status = "Open",
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-5)
        });
        await db.SaveChangesAsync(cancellationToken);

        tenant.BindMember(harbour, DemoIds.Leo, FirmRole.Professional);
        db.Memberships.Add(Member(DemoIds.Leo, FirmRole.Professional));
        db.Watches.Add(new WatchRecord { Id = Guid.NewGuid(), Jurisdiction = "CA", Url = DemoIds.VisitorFormUrl });
        db.Watches.Add(new WatchRecord { Id = Guid.NewGuid(), Jurisdiction = "CA", Url = DemoIds.StudyFormUrl });
        db.Notices.Add(new NoticeRecord
        {
            Id = Guid.NewGuid(),
            Url = DemoIds.VisitorFormUrl,
            PreviousHash = "baseline",
            NewHash = "sample",
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
        _ = release;
    }

    private static TenantRecord Firm(Guid id, string slug, string name, string primary, string accent, string email, string phone, bool ai, string logo)
    {
        return new TenantRecord
        {
            Id = id,
            Slug = slug,
            Name = name,
            PrimaryColor = primary,
            AccentColor = accent,
            ContactEmail = email,
            ContactPhone = phone,
            DataRegion = "CanadaCentral",
            AiReviewEnabled = ai,
            SubscriptionStatus = "Active",
            RetentionMonths = 24,
            PolicyVersion = "2026-10",
            LogoPath = logo
        };
    }

    private static async Task Staff(UserManager<AppUser> users, Guid id, string email, string name, bool platform)
    {
        var user = new AppUser
        {
            Id = id,
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = name,
            IsPlatformAdmin = platform,
            TotpSecret = DemoIds.TotpSecret,
            TotpConfirmed = true
        };
        var result = await users.CreateAsync(user, DemoIds.Password);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
    }

    private static MembershipRecord Member(Guid userId, FirmRole role)
    {
        return new MembershipRecord { Id = Guid.NewGuid(), UserId = userId, Role = role };
    }

    public static async Task PublishCurrentAsync(AppDbContext db, string cataloguePath, bool repinOpenCases, CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(cataloguePath, cancellationToken);
        var hash = ReleaseCodec.Hash(json);
        if (!await db.Releases.AnyAsync(item => item.Hash == hash, cancellationToken))
        {
            db.Releases.Add(new ReleaseRecord { Hash = hash, Json = json, PublishedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(cancellationToken);
        }

        if (!repinOpenCases)
            return;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Cases SET ReleaseHash = {hash} WHERE ReleaseHash <> {hash}",
            cancellationToken);
    }

    public static async Task PatchFamilyFormAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Cases', 'FamilyForm') IS NULL
                ALTER TABLE Cases ADD FamilyForm nvarchar(8) NOT NULL CONSTRAINT DF_Cases_FamilyForm DEFAULT '5645';
            IF COL_LENGTH('Invites', 'FamilyForm') IS NULL
                ALTER TABLE Invites ADD FamilyForm nvarchar(8) NOT NULL CONSTRAINT DF_Invites_FamilyForm DEFAULT '5645';
            """,
            cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE c
            SET FamilyForm = CASE WHEN a.Value = '5707' THEN '5707' ELSE '5645' END
            FROM Cases c
            INNER JOIN Answers a ON a.CaseId = c.Id
            WHERE a.[Key] = 'family.package';
            DELETE FROM Answers WHERE [Key] = 'family.package';
            """,
            cancellationToken);
    }

    public static async Task PatchApplicationsAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Cases', 'CaseMode') IS NULL
                ALTER TABLE Cases ADD CaseMode nvarchar(20) NOT NULL CONSTRAINT DF_Cases_CaseMode DEFAULT 'targeted';
            IF COL_LENGTH('Invites', 'CaseMode') IS NULL
                ALTER TABLE Invites ADD CaseMode nvarchar(20) NOT NULL CONSTRAINT DF_Invites_CaseMode DEFAULT 'targeted';
            IF COL_LENGTH('Cases', 'ApplicationsJson') IS NULL
                ALTER TABLE Cases ADD ApplicationsJson nvarchar(max) NOT NULL CONSTRAINT DF_Cases_ApplicationsJson DEFAULT '[]';
            IF COL_LENGTH('Invites', 'ApplicationsJson') IS NULL
                ALTER TABLE Invites ADD ApplicationsJson nvarchar(max) NOT NULL CONSTRAINT DF_Invites_ApplicationsJson DEFAULT '[]';
            """,
            cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE Cases SET ApplicationsJson = N'[{{"code":"visitor_trv","status":"active"}}]', CaseMode = N'targeted'
                WHERE Program = N'visitor' AND ApplicationsJson = N'[]';
            UPDATE Cases SET ApplicationsJson = N'[{{"code":"study_permit","status":"active"}}]', CaseMode = N'targeted'
                WHERE Program = N'study' AND ApplicationsJson = N'[]';
            UPDATE Invites SET ApplicationsJson = N'[{{"code":"visitor_trv","status":"active"}}]', CaseMode = N'targeted'
                WHERE Program = N'visitor' AND ApplicationsJson = N'[]';
            UPDATE Invites SET ApplicationsJson = N'[{{"code":"study_permit","status":"active"}}]', CaseMode = N'targeted'
                WHERE Program = N'study' AND ApplicationsJson = N'[]';
            """,
            cancellationToken);
    }

    public static async Task EnsureMultiDemoAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var tenant = services.GetRequiredService<TenantContext>();
        if (!await db.Tenants.AnyAsync(item => item.Id == DemoIds.Northline, cancellationToken))
            return;
        tenant.BindForQuery(DemoIds.Northline, true, FirmRole.Professional, DemoIds.Rita);
        var hash = await db.Releases.OrderByDescending(item => item.PublishedAt).Select(item => item.Hash).FirstAsync(cancellationToken);
        if (!await db.Cases.AnyAsync(item => item.Id == DemoIds.MultiCase, cancellationToken))
        {
            db.Cases.Add(new CaseRecord
            {
                Id = DemoIds.MultiCase,
                Program = "visitor",
                FamilyForm = FamilyForms.Standard,
                CaseMode = ApplicationRules.Targeted,
                ApplicationsJson = ApplicationRules.Write(new[]
                {
                    new CaseApp("visitor_trv", ApplicationRules.Active, DateTimeOffset.UtcNow),
                    new CaseApp("study_permit", ApplicationRules.Active, DateTimeOffset.UtcNow)
                }),
                ReleaseHash = hash,
                Phase = CasePhase.Draft,
                ApplicantUserId = DemoIds.Mei,
                ApplicantName = "Mei Nguyen",
                ApplicantEmail = "mei@northline.example",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            Answer(db, DemoIds.MultiCase, "person.family_name", "Nguyen");
            Answer(db, DemoIds.MultiCase, "person.given_names", "Mei");
            Answer(db, DemoIds.MultiCase, "person.date_of_birth", "1992-03-14");
            Answer(db, DemoIds.MultiCase, "visit.purpose", "tourism");
            Answer(db, DemoIds.MultiCase, "study.school_name", "Example College");
        }

        if (!await db.Cases.AnyAsync(item => item.Id == DemoIds.PathwayCase, cancellationToken))
        {
            db.Cases.Add(new CaseRecord
            {
                Id = DemoIds.PathwayCase,
                Program = "exploratory",
                FamilyForm = FamilyForms.Standard,
                CaseMode = ApplicationRules.Exploratory,
                ApplicationsJson = ApplicationRules.Write(new[]
                {
                    new CaseApp("exploratory_pr", ApplicationRules.Active, DateTimeOffset.UtcNow)
                }),
                ReleaseHash = hash,
                Phase = CasePhase.Draft,
                ApplicantUserId = DemoIds.Mei,
                ApplicantName = "Mei Nguyen",
                ApplicantEmail = "mei@northline.example",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            Answer(db, DemoIds.PathwayCase, "person.date_of_birth", "1997-01-15");
            Answer(db, DemoIds.PathwayCase, "person.marital_status", "single");
            Answer(db, DemoIds.PathwayCase, "person.family_name", "Nguyen");
            Answer(db, DemoIds.PathwayCase, "person.given_names", "Mei");
            Answer(db, DemoIds.PathwayCase, "education.level", "bachelors");
            Answer(db, DemoIds.PathwayCase, "education.canadian", "none");
            Answer(db, DemoIds.PathwayCase, "language.english_reading", "9");
            Answer(db, DemoIds.PathwayCase, "language.english_writing", "9");
            Answer(db, DemoIds.PathwayCase, "language.english_listening", "9");
            Answer(db, DemoIds.PathwayCase, "language.english_speaking", "9");
            Answer(db, DemoIds.PathwayCase, "employment.foreign_years", "3");
            Answer(db, DemoIds.PathwayCase, "employment.canadian_years", "0");
            Answer(db, DemoIds.PathwayCase, "ties.sibling", "no");
            Answer(db, DemoIds.PathwayCase, "pnp.nominated", "no");
            Answer(db, DemoIds.PathwayCase, "trades.certificate", "no");
            Answer(db, DemoIds.PathwayCase, "offer.arranged", "yes");
        }

        var pathwayKnown = db.ChangeTracker.Entries<CaseRecord>().Any(entry => entry.Entity.Id == DemoIds.PathwayCase)
            || await db.Cases.AnyAsync(item => item.Id == DemoIds.PathwayCase, cancellationToken);
        var historyKnown = db.ChangeTracker.Entries<AnswerRecord>().Any(entry => entry.Entity.CaseId == DemoIds.PathwayCase && entry.Entity.Key == HistoryRules.Key)
            || await db.Answers.AnyAsync(item => item.CaseId == DemoIds.PathwayCase && item.Key == HistoryRules.Key, cancellationToken);
        if (pathwayKnown && !historyKnown)
            Answer(db, DemoIds.PathwayCase, HistoryRules.Key, "Worked at a cafe in Hanoi from 2018 to 2021, then studied.");

        await db.SaveChangesAsync(cancellationToken);
    }

    public static async Task PatchDraftsAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Answers', 'Origin') IS NULL
                ALTER TABLE Answers ADD Origin nvarchar(20) NOT NULL CONSTRAINT DF_Answers_Origin DEFAULT 'applicant';
            IF COL_LENGTH('Answers', 'Confirmed') IS NULL
                ALTER TABLE Answers ADD Confirmed bit NOT NULL CONSTRAINT DF_Answers_Confirmed DEFAULT 1;
            IF OBJECT_ID('Drafts', 'U') IS NULL
            CREATE TABLE Drafts (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_Drafts PRIMARY KEY,
                TenantId uniqueidentifier NOT NULL,
                CaseId uniqueidentifier NOT NULL,
                DocumentKey nvarchar(200) NOT NULL,
                Status nvarchar(20) NOT NULL,
                Json nvarchar(max) NOT NULL,
                CreatedAt datetimeoffset NOT NULL
            );
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Drafts_CaseId_DocumentKey_Status' AND object_id = OBJECT_ID('Drafts'))
                CREATE INDEX IX_Drafts_CaseId_DocumentKey_Status ON Drafts (CaseId, DocumentKey, Status);
            """,
            cancellationToken);
    }

    public static async Task PatchDocumentsAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Documents', 'Locked') IS NULL
                ALTER TABLE Documents ADD Locked bit NOT NULL CONSTRAINT DF_Documents_Locked DEFAULT 0;
            IF OBJECT_ID('DocumentVersions', 'U') IS NULL
            CREATE TABLE DocumentVersions (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_DocumentVersions PRIMARY KEY,
                TenantId uniqueidentifier NOT NULL,
                CaseId uniqueidentifier NOT NULL,
                DocumentId uniqueidentifier NOT NULL,
                RequirementKey nvarchar(200) NOT NULL,
                BlobName nvarchar(400) NOT NULL,
                DisplayName nvarchar(200) NOT NULL,
                ContentType nvarchar(100) NOT NULL,
                Size bigint NOT NULL,
                UploadedByUserId uniqueidentifier NOT NULL,
                UploadedByName nvarchar(200) NOT NULL,
                UploadedAt datetimeoffset NOT NULL,
                IsCurrent bit NOT NULL
            );
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DocumentVersions_CaseId_RequirementKey' AND object_id = OBJECT_ID('DocumentVersions'))
                CREATE INDEX IX_DocumentVersions_CaseId_RequirementKey ON DocumentVersions (CaseId, RequirementKey);
            INSERT INTO DocumentVersions (Id, TenantId, CaseId, DocumentId, RequirementKey, BlobName, DisplayName, ContentType, Size, UploadedByUserId, UploadedByName, UploadedAt, IsCurrent)
            SELECT NEWID(), d.TenantId, d.CaseId, d.Id, LEFT(d.RequirementKey, 200), LEFT(d.BlobName, 400), LEFT(d.DisplayName, 200), LEFT(d.ContentType, 100), d.Size, c.ApplicantUserId, LEFT(c.ApplicantName, 200), d.UploadedAt, 1
            FROM Documents d
            INNER JOIN Cases c ON c.Id = d.CaseId
            WHERE NOT EXISTS (SELECT 1 FROM DocumentVersions v WHERE v.DocumentId = d.Id);
            """,
            cancellationToken);
    }

    public static async Task PatchPlatformAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Tenants', 'Type') IS NULL
                ALTER TABLE Tenants ADD Type nvarchar(16) NOT NULL CONSTRAINT DF_Tenants_Type DEFAULT 'Firm';
            IF COL_LENGTH('Tenants', 'ParentTenantId') IS NULL
                ALTER TABLE Tenants ADD ParentTenantId uniqueidentifier NULL;
            IF COL_LENGTH('Tenants', 'DataKey') IS NULL
                ALTER TABLE Tenants ADD DataKey nvarchar(64) NOT NULL CONSTRAINT DF_Tenants_DataKey DEFAULT '';
            IF COL_LENGTH('Cases', 'ClientId') IS NULL
                ALTER TABLE Cases ADD ClientId uniqueidentifier NULL;
            IF COL_LENGTH('Cases', 'CarryNote') IS NULL
                ALTER TABLE Cases ADD CarryNote nvarchar(300) NULL;
            IF COL_LENGTH('Invites', 'ClientId') IS NULL
                ALTER TABLE Invites ADD ClientId uniqueidentifier NULL;
            IF COL_LENGTH('Invites', 'PendingUserId') IS NULL
                ALTER TABLE Invites ADD PendingUserId uniqueidentifier NULL;
            IF COL_LENGTH('Invites', 'VerificationHash') IS NULL
                ALTER TABLE Invites ADD VerificationHash nvarchar(128) NULL;
            IF COL_LENGTH('Invites', 'VerificationExpiresAt') IS NULL
                ALTER TABLE Invites ADD VerificationExpiresAt datetimeoffset NULL;
            IF COL_LENGTH('Invites', 'VerificationAttempts') IS NULL
                ALTER TABLE Invites ADD VerificationAttempts int NOT NULL CONSTRAINT DF_Invites_VerificationAttempts DEFAULT 0;
            IF COL_LENGTH('AspNetUsers', 'EmailCodeHash') IS NULL
                ALTER TABLE AspNetUsers ADD EmailCodeHash nvarchar(128) NULL;
            IF COL_LENGTH('AspNetUsers', 'EmailCodeExpiresAt') IS NULL
                ALTER TABLE AspNetUsers ADD EmailCodeExpiresAt datetimeoffset NULL;
            IF COL_LENGTH('AspNetUsers', 'EmailCodeAttempts') IS NULL
                ALTER TABLE AspNetUsers ADD EmailCodeAttempts int NOT NULL CONSTRAINT DF_AspNetUsers_EmailCodeAttempts DEFAULT 0;
            IF OBJECT_ID('TenantDomains', 'U') IS NULL
            CREATE TABLE TenantDomains (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_TenantDomains PRIMARY KEY,
                TenantId uniqueidentifier NOT NULL,
                Host nvarchar(255) NOT NULL,
                IsPrimary bit NOT NULL
            );
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TenantDomains_Host' AND object_id = OBJECT_ID('TenantDomains'))
                CREATE UNIQUE INDEX IX_TenantDomains_Host ON TenantDomains (Host);
            IF OBJECT_ID('FirmProducts', 'U') IS NULL
            CREATE TABLE FirmProducts (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_FirmProducts PRIMARY KEY,
                TenantId uniqueidentifier NOT NULL,
                Product nvarchar(16) NOT NULL,
                Enabled bit NOT NULL
            );
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_FirmProducts_TenantId_Product' AND object_id = OBJECT_ID('FirmProducts'))
                CREATE UNIQUE INDEX IX_FirmProducts_TenantId_Product ON FirmProducts (TenantId, Product);
            IF OBJECT_ID('Clients', 'U') IS NULL
            CREATE TABLE Clients (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_Clients PRIMARY KEY,
                TenantId uniqueidentifier NOT NULL,
                DisplayName nvarchar(200) NOT NULL,
                Email nvarchar(200) NOT NULL,
                Phone nvarchar(40) NOT NULL,
                Status nvarchar(16) NOT NULL,
                OwnerUserId uniqueidentifier NULL,
                Notes nvarchar(max) NOT NULL,
                LinkedUserId uniqueidentifier NULL,
                CreatedAt datetimeoffset NOT NULL,
                UpdatedAt datetimeoffset NOT NULL
            );
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Clients_TenantId_Email' AND object_id = OBJECT_ID('Clients'))
                CREATE INDEX IX_Clients_TenantId_Email ON Clients (TenantId, Email);
            """,
            cancellationToken);
    }

    public static async Task EnsurePlatformAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var tenant = services.GetRequiredService<TenantContext>();
        if (!await db.Tenants.AnyAsync(item => item.Id == WellKnownTenants.PlatformId, cancellationToken))
        {
            db.Tenants.Add(new TenantRecord
            {
                Id = WellKnownTenants.PlatformId,
                Type = TenantKind.Platform,
                DataKey = DataKey.Platform,
                Slug = WellKnownTenants.PlatformSlug,
                Name = WellKnownTenants.PlatformName,
                PrimaryColor = "#171b22",
                AccentColor = "#e0a01a",
                DataRegion = "CanadaCentral",
                SubscriptionStatus = "Active",
                PolicyVersion = "2026-10"
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        await LinkFirmAsync(db, tenant, DemoIds.Northline, "1.1.", true, true, true, cancellationToken);
        await LinkFirmAsync(db, tenant, DemoIds.Harbour, "1.2.", true, false, false, cancellationToken);
        await EnsureMeiAsync(db, tenant, cancellationToken);
        tenant.Clear();
    }

    private static async Task LinkFirmAsync(AppDbContext db, TenantContext tenant, Guid id, string dataKey, bool intake, bool forms, bool crm, CancellationToken cancellationToken)
    {
        var firm = await db.Tenants.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (firm is null || firm.Type == TenantKind.Platform)
            return;
        firm.Type = TenantKind.Firm;
        firm.ParentTenantId ??= WellKnownTenants.PlatformId;
        if (string.IsNullOrWhiteSpace(firm.DataKey))
            firm.DataKey = dataKey;
        if (!await db.TenantDomains.AnyAsync(item => item.TenantId == id, cancellationToken))
        {
            db.TenantDomains.Add(new TenantDomainRecord
            {
                Id = Guid.NewGuid(),
                TenantId = id,
                Host = firm.Slug + ".localhost",
                IsPrimary = true
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        tenant.BindForQuery(id, true, FirmRole.FirmAdmin, Guid.Empty);
        await EnsureProductAsync(db, ProductId.Intake, intake, cancellationToken);
        await EnsureProductAsync(db, ProductId.Forms, forms, cancellationToken);
        await EnsureProductAsync(db, ProductId.Crm, crm, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        tenant.Clear();
    }

    private static async Task EnsureProductAsync(AppDbContext db, ProductId product, bool enabled, CancellationToken cancellationToken)
    {
        var row = await db.FirmProducts.FirstOrDefaultAsync(item => item.Product == product, cancellationToken);
        if (row is null)
        {
            db.FirmProducts.Add(new FirmProductRecord
            {
                Id = Guid.NewGuid(),
                Product = product,
                Enabled = enabled
            });
        }
    }

    private static async Task EnsureMeiAsync(AppDbContext db, TenantContext tenant, CancellationToken cancellationToken)
    {
        if (!await db.Tenants.AnyAsync(item => item.Id == DemoIds.Northline, cancellationToken))
            return;
        tenant.BindForQuery(DemoIds.Northline, true, FirmRole.Professional, DemoIds.Rita);
        if (!await db.Clients.AnyAsync(item => item.Id == DemoIds.MeiClient, cancellationToken))
        {
            var now = DateTimeOffset.UtcNow;
            db.Clients.Add(new ClientRecord
            {
                Id = DemoIds.MeiClient,
                DisplayName = "Mei Nguyen",
                Email = "mei@northline.example",
                Phone = "",
                Status = ClientStatus.Active,
                OwnerUserId = DemoIds.Rita,
                Notes = "Demo client for the visitor and study files.",
                LinkedUserId = DemoIds.Mei,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        var ids = new[] { DemoIds.VisitorCase, DemoIds.StudyCase, DemoIds.MultiCase, DemoIds.PathwayCase };
        var rows = await db.Cases.Where(item => ids.Contains(item.Id) && item.ClientId == null).ToListAsync(cancellationToken);
        foreach (var row in rows)
            row.ClientId = DemoIds.MeiClient;
        await db.SaveChangesAsync(cancellationToken);
        tenant.Clear();
    }

    private static CaseRecord Case(Guid id, string program, string hash, CasePhase phase, string name, string email, DateTimeOffset created, string familyForm)
    {
        return new CaseRecord
        {
            Id = id,
            Program = program,
            FamilyForm = familyForm,
            CaseMode = ApplicationRules.Targeted,
            ApplicationsJson = ApplicationRules.Write(ApplicationRules.FromProgram(program)),
            ReleaseHash = hash,
            Phase = phase,
            ApplicantUserId = DemoIds.Mei,
            ApplicantName = name,
            ApplicantEmail = email,
            CreatedAt = created,
            UpdatedAt = created
        };
    }

    private static void Answer(AppDbContext db, Guid caseId, string key, string value)
    {
        db.Answers.Add(new AnswerRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            Key = key,
            Value = value,
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }
}
