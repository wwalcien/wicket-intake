using Intake.Data;
using Intake.Domain.Products;
using Intake.Domain.Tenancy;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;

namespace Intake.Tests;

public class ProductTests
{
    [Fact]
    public void Data_keys_keep_sibling_firms_apart()
    {
        Assert.True(DataKey.IsValid("1."));
        Assert.True(DataKey.IsValid("1.10."));
        Assert.False(DataKey.IsValid("1.1"));
        Assert.Equal("1.3.", DataKey.Child("1.", 3));
        Assert.Equal(11, DataKey.NextChild(new[] { "1.1.", "1.2.", "1.10." }, "1."));
        Assert.Equal(3, DataKey.NextChild(new[] { "1.1.", "1.2.", "1.1.4." }, "1."));
        Assert.False("1.10.".StartsWith("1.1.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_platform_admin_cannot_accept_a_case()
    {
        var admission = CaseRules.Admit(CasePhase.Submitted, FirmRole.PlatformAdmin, Commands.Accept);
        Assert.IsType<Admission.Deny>(admission);
    }

    [Fact]
    public async Task A_firm_cannot_read_another_firms_products()
    {
        await using var box = await SqlBox.Open();
        var northline = Guid.NewGuid();
        var harbour = Guid.NewGuid();
        box.Db.Tenants.Add(new TenantRecord { Id = northline, Slug = "n-prod", Name = "N" });
        box.Db.Tenants.Add(new TenantRecord { Id = harbour, Slug = "h-prod", Name = "H" });
        await box.Db.SaveChangesAsync();

        box.Tenant.BindForQuery(northline, true, FirmRole.FirmAdmin, Guid.NewGuid());
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Crm, Enabled = true });
        await box.Db.SaveChangesAsync();

        box.Tenant.BindForQuery(harbour, true, FirmRole.FirmAdmin, Guid.NewGuid());
        Assert.Empty(await box.Db.FirmProducts.ToListAsync());

        box.Tenant.BindForQuery(northline, true, FirmRole.FirmAdmin, Guid.NewGuid());
        var own = await box.Db.FirmProducts.SingleAsync();
        Assert.Equal(ProductId.Crm, own.Product);
        Assert.Equal(northline, own.TenantId);
    }

    [Fact]
    public async Task A_suspended_firm_cannot_send_an_invite()
    {
        await using var box = await SqlBox.Open();
        var firm = new TenantRecord { Id = Guid.NewGuid(), Slug = "paused", Name = "Paused", SubscriptionStatus = "Suspended" };
        box.Tenant.BindMember(firm, Guid.NewGuid(), FirmRole.Professional);
        var result = await box.Desk.InviteAsync("mei@example.test", "visitor", "5645");
        Assert.Equal("This firm is suspended.", result.Error);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task Intake_off_blocks_an_invite_and_forms_off_blocks_a_pack()
    {
        await using var box = await SqlBox.Open();
        var firmId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        box.Db.Tenants.Add(new TenantRecord { Id = firmId, Slug = "forms-only", Name = "Forms only", SubscriptionStatus = "Active" });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync();
        box.Tenant.BindMember(firm, userId, FirmRole.Professional);
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Intake, Enabled = false });
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Forms, Enabled = false });
        await box.Db.SaveChangesAsync();

        var invite = await box.Desk.InviteAsync("mei@example.test", "visitor", "5645");
        Assert.Equal("Intake is not included for this firm.", invite.Error);

        var pack = await box.Desk.OpenPackAsync(Guid.NewGuid(), "visitor");
        Assert.Equal("Forms are not included for this firm.", pack.Error);
    }

    [Fact]
    public async Task A_forms_pack_stays_inside_its_firm()
    {
        await using var box = await SqlBox.Open();
        var firmId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        box.Db.Tenants.Add(new TenantRecord { Id = firmId, Slug = "pack", Name = "Pack", SubscriptionStatus = "Active", RepresentsApplicants = true });
        box.Db.Tenants.Add(new TenantRecord { Id = otherId, Slug = "other", Name = "Other", SubscriptionStatus = "Active" });
        box.Db.Releases.Add(new ReleaseRecord
        {
            Hash = "abc",
            Json = """
            {"jurisdiction":"CA","label":"test","provisional":true,"disclaimer":"test","questions":[{"key":"person.family_name","kind":"text","prompt":"Family name"}],"forms":[{"code":"IMM5257","program":"visitor","title":"Visitor","questions":[{"key":"person.family_name","section":"Person","sectionOrder":1,"order":1,"visibleWhen":{"op":"always"},"requiredWhen":{"op":"always"},"legalLabel":"Family name","csvColumn":"family","pdfField":"FamilyName"}],"documents":[]}]}
            """,
            PublishedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync(item => item.Id == firmId);
        box.Tenant.BindMember(firm, userId, FirmRole.Professional);
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Forms, Enabled = true });
        box.Db.Clients.Add(new ClientRecord
        {
            Id = clientId,
            DisplayName = "Mei Nguyen",
            Email = "mei@example.test",
            Phone = "",
            Status = ClientStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();

        var opened = await box.Desk.OpenPackAsync(clientId, "visitor");
        Assert.Null(opened.Error);
        Assert.NotNull(opened.Id);
        var view = await box.Desk.PackAsync(opened.Id!.Value);
        Assert.NotNull(view);
        Assert.Equal("Mei Nguyen", view!.ClientName);
        Assert.Contains(view.Forms, form => form.Code == "IMM5257");
        Assert.True(string.IsNullOrEmpty(view.CarryNote));

        box.Tenant.BindForQuery(otherId, true, FirmRole.Professional, Guid.NewGuid());
        Assert.Empty(await box.Db.Cases.ToListAsync());
        Assert.Empty(await box.Db.Clients.ToListAsync());
    }

    [Fact]
    public async Task A_client_confirms_an_email_code_and_does_not_get_an_authenticator()
    {
        await using var box = await SqlBox.Open();
        var firmId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        box.Db.Tenants.Add(new TenantRecord { Id = firmId, Slug = "join", Name = "Join", SubscriptionStatus = "Active" });
        box.Db.Releases.Add(new ReleaseRecord { Hash = "rel", Json = "{}", PublishedAt = DateTimeOffset.UtcNow });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync();
        box.Tenant.BindMember(firm, userId, FirmRole.Professional);
        box.Db.Clients.Add(new ClientRecord
        {
            Id = clientId,
            DisplayName = "Mei Nguyen",
            Email = "mei-join@example.test",
            Phone = "",
            Status = ClientStatus.Lead,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();

        var invite = await box.Desk.InviteAsync("ignored@example.test", new[] { "visitor_trv" }, "5645", true, clientId);
        Assert.Null(invite.Error);
        box.Tenant.BindPublic(firm);
        var started = await box.Desk.BeginJoinAsync(invite.Token!, "Client-pass-1", true);
        Assert.Null(started.Error);
        var bogus = started.Code == "000000" ? "111111" : "000000";
        var wrong = await box.Desk.ConfirmJoinAsync(invite.Token!, bogus);
        Assert.NotNull(wrong.Error);
        var confirmed = await box.Desk.ConfirmJoinAsync(invite.Token!, started.Code!);
        Assert.Null(confirmed.Error);

        var user = await box.Db.Users.SingleAsync(item => item.Id == confirmed.UserId);
        Assert.True(user.EmailConfirmed);
        Assert.False(user.TotpConfirmed);
        Assert.Null(user.TotpSecret);
        Assert.Equal("Mei Nguyen", user.DisplayName);
    }

    [Fact]
    public async Task An_existing_account_gets_the_file_after_the_sign_in_code()
    {
        await using var box = await SqlBox.Open();
        var firmId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var email = "returning@example.test";
        box.Db.Tenants.Add(new TenantRecord { Id = firmId, Slug = "return", Name = "Return", SubscriptionStatus = "Active" });
        box.Db.Releases.Add(new ReleaseRecord { Hash = "rel", Json = "{}", PublishedAt = DateTimeOffset.UtcNow });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync();
        box.Tenant.BindMember(firm, staffId, FirmRole.Professional);
        box.Db.Clients.Add(new ClientRecord
        {
            Id = clientId,
            DisplayName = "Ada Client",
            Email = email,
            Phone = "",
            Status = ClientStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();
        var account = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = "Ada Client",
            EmailConfirmed = true
        };
        var created = await box.Users.CreateAsync(account, "Client-pass-1");
        Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(error => error.Description)));

        Assert.True(await box.Desk.HasConfirmedAccountAsync(email));
        var invite = await box.Desk.InviteAsync("ignored@example.test", new[] { "visitor_trv" }, "5645", true, clientId);
        Assert.Null(invite.Error);
        Assert.True(await box.Desk.HasOpenInviteAsync(email));
        var blocked = await box.Desk.BeginJoinAsync(invite.Token!, "Client-pass-1", true);
        Assert.Equal("That email already has an account. Sign in instead.", blocked.Error);

        var issued = await box.Desk.BeginSignInCodeAsync(account.Id);
        Assert.Null(issued.Error);
        var bogus = issued.Code == "000000" ? "111111" : "000000";
        var wrong = await box.Desk.ConfirmSignInCodeAsync(account.Id, bogus);
        Assert.Equal("That code does not match.", wrong.Error);
        var confirmed = await box.Desk.ConfirmSignInCodeAsync(account.Id, issued.Code!);
        Assert.Null(confirmed.Error);
        Assert.NotNull(confirmed.CaseId);
        var row = await box.Db.Cases.SingleAsync();
        Assert.Equal(account.Id, row.ApplicantUserId);
        Assert.Equal(clientId, row.ClientId);
        Assert.Equal(1, await box.Db.Memberships.CountAsync(item => item.UserId == account.Id));
        Assert.NotNull((await box.Db.Invites.SingleAsync()).AcceptedAt);
        Assert.Equal(account.Id, (await box.Db.Clients.SingleAsync()).LinkedUserId);

        box.Tenant.BindMember(firm, staffId, FirmRole.Professional);
        var again = await box.Desk.InviteAsync("ignored@example.test", new[] { "study_permit" }, "5645", true, clientId);
        Assert.Null(again.Error);
        var second = await box.Desk.BeginSignInCodeAsync(account.Id);
        var opened = await box.Desk.ConfirmSignInCodeAsync(account.Id, second.Code!);
        Assert.Null(opened.Error);
        Assert.NotNull(opened.CaseId);
        Assert.Equal(2, await box.Db.Cases.CountAsync(item => item.ApplicantUserId == account.Id));
        Assert.Equal(1, await box.Db.Memberships.CountAsync(item => item.UserId == account.Id));
    }

    [Fact]
    public async Task Archiving_a_client_file_deletes_its_passport_and_cv()
    {
        await using var box = await SqlBox.Open();
        var firmId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var otherClient = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var otherCase = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        box.Db.Tenants.Add(new TenantRecord { Id = firmId, Slug = "archive", Name = "Archive", SubscriptionStatus = "Active" });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync();
        box.Tenant.BindMember(firm, userId, FirmRole.Professional);
        box.Db.Clients.Add(Client(clientId, "Ada Client", "ada-client@example.test", now));
        box.Db.Clients.Add(Client(otherClient, "Other", "other-client@example.test", now));
        box.Db.Cases.Add(File(caseId, clientId, now));
        box.Db.Cases.Add(File(otherCase, otherClient, now));
        var passportId = Guid.NewGuid();
        box.Db.Documents.Add(Upload(passportId, caseId, "doc.passport", "passport.pdf", "blob-passport", now));
        box.Db.Documents.Add(Upload(Guid.NewGuid(), caseId, "doc.resume", "cv.pdf", "blob-cv", now));
        box.Db.DocumentVersions.Add(Copy(caseId, passportId, "doc.passport", "blob-passport-old", now));
        box.Db.Documents.Add(Upload(Guid.NewGuid(), otherCase, "doc.passport", "other.pdf", "blob-other", now));
        box.Db.Drafts.Add(new DraftRecord { Id = Guid.NewGuid(), CaseId = caseId, DocumentKey = "doc.passport", Status = "open", Json = "{}", CreatedAt = now });
        box.Db.Answers.Add(new AnswerRecord { Id = Guid.NewGuid(), CaseId = caseId, Key = "passport.number", Value = "P1", Origin = "document", Confirmed = true, UpdatedAt = now });
        await box.Db.SaveChangesAsync();
        await box.Blobs.SaveAsync("blob-passport", new byte[] { 1 }, "application/pdf", CancellationToken.None);
        await box.Blobs.SaveAsync("blob-cv", new byte[] { 2 }, "application/pdf", CancellationToken.None);
        await box.Blobs.SaveAsync("blob-passport-old", new byte[] { 3 }, "application/pdf", CancellationToken.None);
        await box.Blobs.SaveAsync("blob-other", new byte[] { 4 }, "application/pdf", CancellationToken.None);

        var wrong = await box.Desk.ArchiveAsync(otherClient, caseId);
        Assert.Equal("That file is not on this client.", wrong);
        Assert.Equal(2, await box.Db.Documents.CountAsync(item => item.CaseId == caseId));

        Assert.Null(await box.Desk.ArchiveAsync(clientId, caseId));
        var row = await box.Db.Cases.SingleAsync(item => item.Id == caseId);
        Assert.NotNull(row.ErasedAt);
        Assert.Equal("Archived", row.ApplicantName);
        Assert.Empty(await box.Db.Documents.Where(item => item.CaseId == caseId).ToListAsync());
        Assert.Empty(await box.Db.DocumentVersions.Where(item => item.CaseId == caseId).ToListAsync());
        Assert.Empty(await box.Db.Drafts.Where(item => item.CaseId == caseId).ToListAsync());
        Assert.Empty(await box.Db.Answers.Where(item => item.CaseId == caseId).ToListAsync());
        Assert.False(box.Blobs.Files.ContainsKey("blob-passport"));
        Assert.False(box.Blobs.Files.ContainsKey("blob-cv"));
        Assert.False(box.Blobs.Files.ContainsKey("blob-passport-old"));
        Assert.True(box.Blobs.Files.ContainsKey("blob-other"));
        Assert.NotNull(await box.Db.Clients.SingleOrDefaultAsync(item => item.Id == clientId));
        Assert.Single(await box.Db.Documents.Where(item => item.CaseId == otherCase).ToListAsync());
    }

    private static ClientRecord Client(Guid id, string name, string email, DateTimeOffset now) => new()
    {
        Id = id,
        DisplayName = name,
        Email = email,
        Phone = "",
        Status = ClientStatus.Active,
        CreatedAt = now,
        UpdatedAt = now
    };

    private static CaseRecord File(Guid id, Guid clientId, DateTimeOffset now) => new()
    {
        Id = id,
        Program = "visitor",
        ReleaseHash = "rel",
        Phase = CasePhase.Draft,
        ClientId = clientId,
        ApplicantName = "Ada Client",
        ApplicantEmail = "ada-client@example.test",
        CreatedAt = now,
        UpdatedAt = now
    };

    private static DocumentRecord Upload(Guid id, Guid caseId, string key, string name, string blob, DateTimeOffset now) => new()
    {
        Id = id,
        CaseId = caseId,
        RequirementKey = key,
        BlobName = blob,
        DisplayName = name,
        ContentType = "application/pdf",
        Size = 1,
        UploadedAt = now
    };

    private static DocumentVersionRecord Copy(Guid caseId, Guid documentId, string key, string blob, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        CaseId = caseId,
        DocumentId = documentId,
        RequirementKey = key,
        BlobName = blob,
        DisplayName = "earlier.pdf",
        ContentType = "application/pdf",
        Size = 1,
        UploadedByName = "Ada Client",
        UploadedAt = now,
        IsCurrent = false
    };
}
