using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;

namespace Intake.Tests;

public class CarryTests
{
    [Fact]
    public void Visit_study_and_the_appointment_stay_on_the_source_file()
    {
        Assert.True(CarryRules.StaysOnTheFile("visit.purpose"));
        Assert.True(CarryRules.StaysOnTheFile("study.school_name"));
        Assert.True(CarryRules.StaysOnTheFile("representation.consent"));
        Assert.True(CarryRules.StaysOnTheFile("representation.signature_date"));
        Assert.True(CarryRules.StaysOnTheFile("representative.name"));
        Assert.True(CarryRules.StaysOnTheFile(FamilyForms.Key));
        Assert.False(CarryRules.StaysOnTheFile("person.family_name"));
        Assert.False(CarryRules.StaysOnTheFile("passport.number"));
        Assert.False(CarryRules.StaysOnTheFile("doc.passport"));
        Assert.Equal("Brought from Best PR pathway.", CarryRules.Note(new[] { "Best PR pathway" }));
        Assert.Equal("Brought from Study permit and Best PR pathway.", CarryRules.Note(new[] { "Study permit", "Best PR pathway" }));
    }

    [Fact]
    public async Task A_new_pack_copies_the_latest_answers_and_a_fresh_passport_copy()
    {
        await using var box = await SqlBox.Open();
        var firm = await Firm(box);
        var clientId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        box.Db.Clients.Add(Client(clientId, "Ada Client", "ada-carry@example.test", now));
        var pathwayId = Guid.NewGuid();
        var studyId = Guid.NewGuid();
        var erasedId = Guid.NewGuid();
        var passport = new byte[] { 9, 8, 7, 6, 5 };
        var sourceBlob = "src/" + pathwayId.ToString("N") + "/passport";
        await box.Blobs.SaveAsync(sourceBlob, passport, "application/pdf", CancellationToken.None);
        box.Db.Cases.Add(Case(pathwayId, clientId, "exploratory", now.AddDays(-3)));
        box.Db.Cases.Add(Case(studyId, clientId, "study", now.AddDays(-1)));
        var erased = Case(erasedId, clientId, "visitor", now);
        erased.ErasedAt = now;
        box.Db.Cases.Add(erased);
        Answer(box, pathwayId, "person.family_name", "Ada", now.AddDays(-3));
        Answer(box, pathwayId, "person.phone", "6045550199", now.AddDays(-3));
        Answer(box, pathwayId, "family.mother_name", "Lien", now.AddDays(-3));
        Answer(box, pathwayId, "passport.number", "LIVEPASS", now.AddDays(-3), confirmed: false);
        Answer(box, pathwayId, "visit.purpose", "tourism", now.AddDays(-3));
        Answer(box, pathwayId, "representation.consent", "yes", now.AddDays(-3));
        Answer(box, pathwayId, "study.school_name", "Nope School", now.AddDays(-3));
        Answer(box, studyId, "person.family_name", "Bea", now.AddDays(-1));
        Answer(box, studyId, "person.phone", "   ", now.AddDays(-1));
        Answer(box, studyId, "visit.purpose", "family", now);
        Answer(box, erasedId, "person.family_name", "Zed", now);
        Answer(box, erasedId, "passport.number", "ERASEDNUM", now);
        var documentId = Guid.NewGuid();
        box.Db.Documents.Add(new DocumentRecord
        {
            Id = documentId,
            CaseId = pathwayId,
            RequirementKey = "doc.passport",
            BlobName = sourceBlob,
            DisplayName = "passport.pdf",
            ContentType = "application/pdf",
            Size = passport.Length,
            Locked = true,
            UploadedAt = now.AddDays(-3)
        });
        box.Db.Documents.Add(new DocumentRecord
        {
            Id = Guid.NewGuid(),
            CaseId = pathwayId,
            RequirementKey = "doc.resume",
            BlobName = "src/missing",
            DisplayName = "cv.pdf",
            ContentType = "application/pdf",
            Size = 4,
            UploadedAt = now.AddDays(-3)
        });
        box.Db.DocumentVersions.Add(new DocumentVersionRecord
        {
            Id = Guid.NewGuid(),
            CaseId = pathwayId,
            DocumentId = documentId,
            RequirementKey = "doc.passport",
            BlobName = sourceBlob,
            DisplayName = "passport.pdf",
            ContentType = "application/pdf",
            Size = passport.Length,
            UploadedByUserId = Guid.NewGuid(),
            UploadedByName = "Ada Source",
            UploadedAt = now.AddDays(-3),
            IsCurrent = true
        });
        await box.Db.SaveChangesAsync();

        var opened = await box.Desk.OpenPackAsync(clientId, "visitor");
        Assert.Null(opened.Error);
        var id = opened.Id!.Value;
        var answers = await box.Db.Answers.Where(item => item.CaseId == id).ToListAsync();
        Assert.Equal("Bea", answers.Single(item => item.Key == "person.family_name").Value);
        Assert.Equal("6045550199", answers.Single(item => item.Key == "person.phone").Value);
        Assert.Equal("Lien", answers.Single(item => item.Key == "family.mother_name").Value);
        var passportAnswer = answers.Single(item => item.Key == "passport.number");
        Assert.Equal("LIVEPASS", passportAnswer.Value);
        Assert.False(passportAnswer.Confirmed);
        Assert.Equal(CarryRules.Origin, passportAnswer.Origin);
        Assert.DoesNotContain(answers, item => item.Key == "visit.purpose");
        Assert.DoesNotContain(answers, item => item.Key == "representation.consent");
        Assert.DoesNotContain(answers, item => item.Key == "study.school_name");
        Assert.DoesNotContain(answers, item => item.Value == "Zed" || item.Value == "ERASEDNUM");

        var copy = await box.Db.Documents.SingleAsync(item => item.CaseId == id && item.RequirementKey == "doc.passport");
        Assert.NotEqual(sourceBlob, copy.BlobName);
        Assert.False(copy.Locked);
        Assert.Equal(passport.Length, copy.Size);
        Assert.Equal(passport, await box.Blobs.ReadAsync(copy.BlobName, CancellationToken.None));
        Assert.DoesNotContain(await box.Db.Documents.Where(item => item.CaseId == id).Select(item => item.RequirementKey).ToListAsync(), key => key == "doc.resume");
        var version = await box.Db.DocumentVersions.SingleAsync(item => item.CaseId == id && item.IsCurrent && item.RequirementKey == "doc.passport");
        Assert.Equal("Ada Source", version.UploadedByName);
        Assert.Equal(copy.BlobName, version.BlobName);
        var row = await box.Db.Cases.SingleAsync(item => item.Id == id);
        Assert.Equal("Brought from Study permit and Best PR pathway.", row.CarryNote);

        Assert.Null(await box.Desk.ArchiveAsync(clientId, pathwayId));
        Assert.Null(await box.Blobs.ReadAsync(sourceBlob, CancellationToken.None));
        Assert.Equal(passport, await box.Blobs.ReadAsync(copy.BlobName, CancellationToken.None));
        var kept = await box.Db.Documents.SingleAsync(item => item.CaseId == id && item.RequirementKey == "doc.passport");
        Assert.Equal(copy.BlobName, kept.BlobName);
    }

    [Fact]
    public async Task An_outland_spouse_file_brings_the_pathway_passport_and_names()
    {
        await using var box = await SqlBox.Open();
        var firm = await Firm(box);
        var clientId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        box.Db.Clients.Add(Client(clientId, "Ada Client", "ada-spouse@example.test", now));
        var pathwayId = Guid.NewGuid();
        var passport = new byte[] { 4, 4, 4, 4 };
        var sourceBlob = "src/" + pathwayId.ToString("N") + "/passport";
        await box.Blobs.SaveAsync(sourceBlob, passport, "application/pdf", CancellationToken.None);
        box.Db.Cases.Add(Case(pathwayId, clientId, "exploratory", now.AddDays(-2)));
        Answer(box, pathwayId, "person.family_name", "Ada", now.AddDays(-2));
        Answer(box, pathwayId, "person.given_names", "Quill", now.AddDays(-2));
        Answer(box, pathwayId, "family.mother_name", "Lien", now.AddDays(-2));
        Answer(box, pathwayId, "passport.number", "LIVEPASS", now.AddDays(-2));
        Answer(box, pathwayId, "visit.purpose", "tourism", now.AddDays(-2));
        Answer(box, pathwayId, "representation.consent", "yes", now.AddDays(-2));
        var documentId = Guid.NewGuid();
        box.Db.Documents.Add(new DocumentRecord
        {
            Id = documentId,
            CaseId = pathwayId,
            RequirementKey = "doc.passport",
            BlobName = sourceBlob,
            DisplayName = "passport.pdf",
            ContentType = "application/pdf",
            Size = passport.Length,
            UploadedAt = now.AddDays(-2)
        });
        box.Db.DocumentVersions.Add(new DocumentVersionRecord
        {
            Id = Guid.NewGuid(),
            CaseId = pathwayId,
            DocumentId = documentId,
            RequirementKey = "doc.passport",
            BlobName = sourceBlob,
            DisplayName = "passport.pdf",
            ContentType = "application/pdf",
            Size = passport.Length,
            UploadedByUserId = Guid.NewGuid(),
            UploadedByName = "Ada Source",
            UploadedAt = now.AddDays(-2),
            IsCurrent = true
        });
        await box.Db.SaveChangesAsync();

        var invite = await box.Desk.InviteAsync("ignored@example.test", new[] { "family_sponsor_outland" }, "5645", true, clientId);
        Assert.Null(invite.Error);
        var started = await box.Desk.BeginJoinAsync(invite.Token!, "Client-pass-1", true);
        Assert.Null(started.Error);
        var confirmed = await box.Desk.ConfirmJoinAsync(invite.Token!, started.Code!);
        Assert.Null(confirmed.Error);
        var id = confirmed.CaseId!.Value;

        box.Tenant.BindMember(firm, firm.Id, FirmRole.Professional);
        var file = await box.Desk.OpenAsync(id);
        Assert.NotNull(file);
        Assert.Equal("Brought from Best PR pathway.", file!.CarryNote);
        Assert.Equal("Ada", file.Questions.Single(item => item.Key == "person.family_name").Value);
        Assert.Equal("Lien", file.Questions.Single(item => item.Key == "family.mother_name").Value);
        Assert.Equal("LIVEPASS", file.Questions.Single(item => item.Key == "passport.number").Value);
        Assert.Contains(file.Documents, item => item.Key == "doc.passport" && item.Uploaded);
        Assert.DoesNotContain(file.Questions, item => item.Key == "visit.purpose");
        Assert.DoesNotContain(file.Questions, item => item.Key == "family.relationship" && !string.IsNullOrWhiteSpace(item.Value));
        var answers = await box.Db.Answers.Where(item => item.CaseId == id).ToListAsync();
        Assert.DoesNotContain(answers, item => item.Key is "visit.purpose" or "representation.consent" or "family.relationship");
        var copy = await box.Db.Documents.SingleAsync(item => item.CaseId == id && item.RequirementKey == "doc.passport");
        Assert.NotEqual(sourceBlob, copy.BlobName);
        Assert.False(copy.Locked);
        Assert.Equal(passport, await box.Blobs.ReadAsync(copy.BlobName, CancellationToken.None));

        var pack = await box.Desk.PackAsync(id);
        Assert.NotNull(pack);
        Assert.Equal("Brought from Best PR pathway.", pack!.CarryNote);
        Assert.Contains(pack.Forms, form => form.Code == "IDENTITY");
        Assert.DoesNotContain(pack.Forms, form => form.Code == "IMM5257");

        Assert.Null(await box.Desk.ArchiveAsync(clientId, pathwayId));
        Assert.Null(await box.Blobs.ReadAsync(sourceBlob, CancellationToken.None));
        Assert.Equal(passport, await box.Blobs.ReadAsync(copy.BlobName, CancellationToken.None));
    }

    private static async Task<TenantRecord> Firm(SqlBox box)
    {
        var firmId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var json = CatalogueJson();
        box.Db.Tenants.Add(new TenantRecord
        {
            Id = firmId,
            Slug = "carry-" + firmId.ToString("N")[..8],
            Name = "Carry",
            SubscriptionStatus = "Active",
            RepresentsApplicants = true
        });
        box.Db.Releases.Add(new ReleaseRecord { Hash = ReleaseCodec.Hash(json), Json = json, PublishedAt = DateTimeOffset.UtcNow });
        await box.Db.SaveChangesAsync();
        var firm = await box.Db.Tenants.SingleAsync(item => item.Id == firmId);
        box.Tenant.BindMember(firm, staffId, FirmRole.Professional);
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Intake, Enabled = true });
        box.Db.FirmProducts.Add(new FirmProductRecord { Id = Guid.NewGuid(), Product = ProductId.Forms, Enabled = true });
        await box.Db.SaveChangesAsync();
        return firm;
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

    private static CaseRecord Case(Guid id, Guid clientId, string program, DateTimeOffset at)
    {
        var apps = ApplicationRules.FromProgram(program);
        return new CaseRecord
        {
            Id = id,
            Program = ApplicationRules.PrimaryProgram(apps, program),
            FamilyForm = FamilyForms.Standard,
            CaseMode = ApplicationRules.ModeOf(apps),
            ApplicationsJson = ApplicationRules.Write(apps),
            ReleaseHash = ReleaseCodec.Hash(CatalogueJson()),
            Phase = CasePhase.Draft,
            ClientId = clientId,
            ApplicantUserId = Guid.NewGuid(),
            ApplicantEmail = "ada-carry@example.test",
            ApplicantName = "Ada Client",
            CreatedAt = at,
            UpdatedAt = at
        };
    }

    private static void Answer(SqlBox box, Guid caseId, string key, string value, DateTimeOffset at, bool confirmed = true)
    {
        box.Db.Answers.Add(new AnswerRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            Key = key,
            Value = value,
            Origin = "applicant",
            Confirmed = confirmed,
            UpdatedAt = at
        });
    }

    private static string CatalogueJson()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "catalogue", "ca-mvp.release.json"))
        };
        return File.ReadAllText(candidates.First(File.Exists));
    }
}
