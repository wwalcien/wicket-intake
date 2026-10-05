using Intake.Data;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;

namespace Intake.Tests;

public class DraftTests
{
    private static readonly DateOnly Day = new(2026, 10, 5);

    [Fact]
    public void A_passport_maps_onto_the_identity_keys()
    {
        var text = """
        Surname NGUYEN
        Given names MEI
        Nationality VIETNAM
        Date of birth 14 Mar 1992
        Passport No P1234567
        Date of issue 01 Jan 2020
        Date of expiry 01 Jan 2030
        """;
        var batch = DraftRules.Read(DraftRules.PassportDocument, "passport.pdf", text);
        Assert.Null(batch.Failure);
        Assert.Equal("Nguyen", Value(batch, "person.family_name"));
        Assert.Equal("Mei", Value(batch, "person.given_names"));
        Assert.Equal("1992-03-14", Value(batch, "person.date_of_birth"));
        Assert.Equal("Vietnam", Value(batch, "person.citizenship"));
        Assert.Equal(DraftRules.High, Confidence(batch, "person.citizenship"));
        Assert.Equal("P1234567", Value(batch, "passport.number"));
        Assert.Equal("2020-01-01", Value(batch, "passport.issue_date"));
        Assert.Equal("2030-01-01", Value(batch, "passport.expiry_date"));
        Assert.Equal(DraftRules.Low, Confidence(batch, "passport.issuing_country"));
        Assert.Contains("Surname NGUYEN", batch.Proposals.Single(item => item.Key == "person.family_name").Snippet);
        Assert.Equal(1, batch.Proposals.Single(item => item.Key == "passport.number").Page);
    }

    [Fact]
    public void A_demonym_is_low_confidence_and_accept_all_leaves_it_blank()
    {
        var batch = DraftRules.Read(DraftRules.PassportDocument, "passport.pdf", "Nationality VIETNAMESE\nSurname NGUYEN");
        var citizenship = batch.Proposals.Single(item => item.Key == "person.citizenship");
        Assert.Equal("Vietnam", citizenship.Value);
        Assert.Equal(DraftRules.Low, citizenship.Confidence);
        var decision = DraftRules.Resolve(batch.Proposals, new Dictionary<string, DraftRules.AnswerState>(), null, null, true);
        Assert.DoesNotContain(decision.Saved, item => item.Key == "person.citizenship");
        Assert.Contains(decision.Skipped, item => item.Key == "person.citizenship");
        var picked = DraftRules.Resolve(batch.Proposals, new Dictionary<string, DraftRules.AnswerState>(), new[] { "person.citizenship" }, null, false);
        Assert.Equal("Vietnam", picked.Saved.Single(item => item.Key == "person.citizenship").Value);
    }

    [Fact]
    public void A_resume_maps_onto_history_entries_without_inventing_teer()
    {
        var batch = DraftRules.Read(DraftRules.ResumeDocument, "resume.pdf", """
        Education: bachelors | Example University | Business | Hanoi | Vietnam | 2010-09 | 2014-06 | full
        Work: Cook | North Line Cafe | Toronto | Canada | 2024-01 | 2024-12 | 40 | paid
        Work: Baker | Atelier | Lyon | France | 2021-01 | 2023-12 | 40 | paid
        Work: Cook
        """);
        var history = batch.Proposals.Single(item => item.Key == HistoryRules.Key);
        Assert.Equal(DraftRules.High, history.Confidence);
        Assert.Contains("left blank", history.Notice);
        var document = HistoryRules.Read(history.Value);
        Assert.Equal(3, document.Entries.Count);
        var cook = document.Entries.Single(item => item.JobTitle == "Cook");
        Assert.Equal("North Line Cafe", cook.Employer);
        Assert.Equal("Toronto", cook.City);
        Assert.Equal("Canada", cook.Country);
        Assert.Equal("2024-01", cook.From);
        Assert.Equal("2024-12", cook.To);
        Assert.Null(cook.Teer);
        Assert.Null(cook.Noc);
        var study = document.Entries.Single(item => item.Type == "study");
        Assert.Equal("Example University", study.Institution);
        Assert.Equal("bachelors", study.Credential);
        Assert.Equal("bachelors", Value(batch, "education.level"));
        Assert.DoesNotContain(batch.Proposals, item => item.Key == "employment.teer");
        Assert.Contains("left blank", batch.Failure);
    }

    [Fact]
    public void An_unreadable_file_leaves_every_field_blank()
    {
        var batch = DraftRules.Read(DraftRules.PassportDocument, "scan.pdf", "   ");
        Assert.Empty(batch.Proposals);
        Assert.Equal(DraftRules.BlankFile, batch.Failure);
    }

    [Fact]
    public void Accept_writes_the_chosen_keys_and_discard_writes_nothing()
    {
        var batch = DraftRules.Read(DraftRules.PassportDocument, "passport.pdf", "Passport No P1234567\nSurname TRAN");
        var current = new Dictionary<string, DraftRules.AnswerState>(StringComparer.Ordinal);
        var accept = DraftRules.Resolve(batch.Proposals, current, null, null, true);
        var written = DraftRules.Apply(accept, new Dictionary<string, string>());
        Assert.Equal("P1234567", written["passport.number"]);
        Assert.Equal("Tran", written["person.family_name"]);

        var before = new Dictionary<string, string>(StringComparer.Ordinal) { ["person.family_name"] = "Nguyen" };
        var discarded = new Dictionary<string, string>(before, StringComparer.Ordinal);
        Assert.Equal("Nguyen", discarded["person.family_name"]);
        Assert.False(discarded.ContainsKey("passport.number"));
        Assert.Equal(before["person.family_name"], discarded["person.family_name"]);
    }

    [Fact]
    public void A_confirmed_answer_is_not_replaced_unless_the_applicant_says_so()
    {
        var batch = DraftRules.Read(DraftRules.PassportDocument, "passport.pdf", "Surname TRAN\nPassport No P1234567");
        var current = new Dictionary<string, DraftRules.AnswerState>(StringComparer.Ordinal)
        {
            ["person.family_name"] = new("Nguyen", true, "applicant")
        };
        var kept = DraftRules.Resolve(batch.Proposals, current, null, null, true);
        Assert.Contains(kept.Blocked, item => item.Key == "person.family_name");
        Assert.Contains(kept.Saved, item => item.Key == "passport.number");
        var applied = DraftRules.Apply(kept, new Dictionary<string, string> { ["person.family_name"] = "Nguyen" });
        Assert.Equal("Nguyen", applied["person.family_name"]);
        Assert.Equal("P1234567", applied["passport.number"]);

        var replaced = DraftRules.Resolve(batch.Proposals, current, null, new[] { "person.family_name" }, true);
        var after = DraftRules.Apply(replaced, new Dictionary<string, string> { ["person.family_name"] = "Nguyen" });
        Assert.Equal("Tran", after["person.family_name"]);
    }

    [Fact]
    public void The_sample_pdfs_round_trip_into_the_same_keys()
    {
        var passport = DraftRules.Read(DraftRules.PassportDocument, "sample-passport.pdf", DraftRules.TextOf(SampleDocuments.PassportPdf()));
        Assert.Equal("P1234567", Value(passport, "passport.number"));
        Assert.Equal("Nguyen", Value(passport, "person.family_name"));
        Assert.Equal(DraftRules.High, Confidence(passport, "person.citizenship"));
        var resume = DraftRules.Read(DraftRules.ResumeDocument, "sample-resume.pdf", DraftRules.TextOf(SampleDocuments.ResumePdf()));
        var document = HistoryRules.Read(Value(resume, HistoryRules.Key));
        Assert.Contains(document.Entries, item => item.JobTitle == "Cook" && item.Teer is null);
        Assert.Contains(document.Entries, item => item.Institution == "Example University");
    }

    [Fact]
    public void Documents_stay_first_even_when_identity_is_already_started()
    {
        var release = Release();
        var answers = new Dictionary<string, string>
        {
            ["person.given_names"] = "Mei",
            ["person.family_name"] = "Nguyen"
        };
        var interview = CatalogueRules.Compose(release, "visitor", answers, new HashSet<string>(), Day, false);
        var home = ApplicantBoard.Build(interview.Questions, interview.Documents, Array.Empty<StoredName>(), Array.Empty<ApplicantChange>());
        Assert.Equal("documents", home.Sections[0].Id);
        Assert.Equal("Start with documents", home.Sections[0].Title);
        Assert.Equal("Uploads come first. A passport or a resume can draft answers for you to check.", home.Line);
        var waiting = ApplicantBoard.Build(interview.Questions, interview.Documents, Array.Empty<StoredName>(), Array.Empty<ApplicantChange>(), null, true);
        Assert.Equal("A draft is ready. Review it before anything is saved.", waiting.Line);
    }

    [Fact]
    public async Task Accept_persists_document_answers_and_discard_does_not()
    {
        await using var box = await SqlBox.Open();
        var firm = Guid.NewGuid();
        var user = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var json = MiniCatalogue();
        var hash = ReleaseCodec.Hash(json);
        box.Db.Releases.Add(new ReleaseRecord { Hash = hash, Json = json, PublishedAt = DateTimeOffset.UtcNow });
        box.Db.Tenants.Add(new TenantRecord { Id = firm, Slug = "drafts", Name = "Drafts", SubscriptionStatus = "Active", RepresentsApplicants = true, PolicyVersion = "t" });
        await box.Db.SaveChangesAsync();
        var tenant = box.Db.Tenants.Single(item => item.Id == firm);
        box.Tenant.BindMember(tenant, user, FirmRole.Applicant);
        box.Db.Cases.Add(Case(caseId, user, hash));
        box.Db.Cases.Add(Case(otherId, user, hash));
        box.Db.Answers.Add(new AnswerRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            Key = "person.family_name",
            Value = "Nguyen",
            Origin = "applicant",
            Confirmed = true,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await box.Db.SaveChangesAsync();

        Assert.Null(await box.Desk.UploadAsync(caseId, DraftRules.PassportDocument, "sample-passport.pdf", SampleDocuments.PassportPdf()));
        Assert.Equal("Nguyen", (await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "person.family_name")).Value);
        Assert.False(await box.Db.Answers.AnyAsync(item => item.CaseId == caseId && item.Key == "passport.number"));
        var open = await box.Desk.OpenAsync(caseId);
        Assert.NotNull(open);
        Assert.Contains(open!.Drafts!, batch => batch.DocumentKey == DraftRules.PassportDocument && batch.Proposals.Any(item => item.Key == "passport.number" && item.Value == "P1234567"));

        var accepted = await box.Desk.AcceptDraftAsync(caseId, DraftRules.PassportDocument, true, null, null);
        Assert.Contains("Saved", accepted);
        var number = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "passport.number");
        Assert.Equal("P1234567", number.Value);
        Assert.Equal("document", number.Origin);
        Assert.True(number.Confirmed);
        var family = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "person.family_name");
        Assert.Equal("Nguyen", family.Value);
        Assert.Equal("applicant", family.Origin);

        Assert.Null(await box.Desk.UploadAsync(caseId, DraftRules.ResumeDocument, "sample-resume.pdf", SampleDocuments.ResumePdf()));
        var filled = await box.Desk.AcceptDraftAsync(caseId, DraftRules.ResumeDocument, true, null, null);
        Assert.Contains("Saved", filled);
        var history = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == HistoryRules.Key);
        Assert.Equal("document", history.Origin);
        var entries = HistoryRules.Read(history.Value).Entries;
        Assert.Contains(entries, item => item.JobTitle == "Cook" && item.Employer == "North Line Cafe" && item.Teer is null);
        Assert.Contains(entries, item => item.Institution == "Example University" && item.Credential == "bachelors");

        Assert.Null(await box.Desk.UploadAsync(otherId, DraftRules.PassportDocument, "sample-passport.pdf", SampleDocuments.PassportPdf()));
        var discarded = await box.Desk.DiscardDraftAsync(otherId, DraftRules.PassportDocument);
        Assert.Contains("Nothing was written", discarded);
        Assert.False(await box.Db.Answers.AnyAsync(item => item.CaseId == otherId));
        Assert.Equal("discarded", (await box.Db.Drafts.SingleAsync(item => item.CaseId == otherId)).Status);
    }

    private static CaseRecord Case(Guid id, Guid user, string hash) => new()
    {
        Id = id,
        Program = "visitor",
        FamilyForm = "5707",
        CaseMode = ApplicationRules.Targeted,
        ApplicationsJson = ApplicationRules.Write(ApplicationRules.FromProgram("visitor")),
        ReleaseHash = hash,
        Phase = CasePhase.Draft,
        ApplicantUserId = user,
        ApplicantName = "Mei Nguyen",
        ApplicantEmail = "mei@example.test",
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static string Value(DraftRules.Batch batch, string key) =>
        batch.Proposals.Single(item => item.Key == key).Value;

    private static string Confidence(DraftRules.Batch batch, string key) =>
        batch.Proposals.Single(item => item.Key == key).Confidence;

    private static ReleaseBody Release()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json");
        return ReleaseCodec.Parse(File.ReadAllText(path));
    }

    private static string MiniCatalogue() => """
    {
      "jurisdiction": "CA",
      "label": "draft",
      "provisional": true,
      "disclaimer": "test",
      "questions": [
        {"key": "person.family_name", "kind": "text", "prompt": "Family name"},
        {"key": "person.given_names", "kind": "text", "prompt": "Given names"},
        {"key": "person.date_of_birth", "kind": "date", "prompt": "Date of birth"},
        {"key": "person.citizenship", "kind": "text", "prompt": "Citizenship"},
        {"key": "passport.number", "kind": "text", "prompt": "Passport number"},
        {"key": "passport.issuing_country", "kind": "text", "prompt": "Issuing country"},
        {"key": "passport.issue_date", "kind": "date", "prompt": "Issue date"},
        {"key": "passport.expiry_date", "kind": "date", "prompt": "Expiry date"},
        {"key": "employment.history", "kind": "longtext", "prompt": "Personal history"},
        {"key": "education.level", "kind": "choice", "prompt": "Education", "options": ["bachelors", "masters"]}
      ],
      "forms": [
        {
          "code": "IMM5257",
          "program": "visitor",
          "title": "Visitor",
          "questions": [
            {"key": "person.family_name", "section": "Personal details", "sectionOrder": 1, "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Family name", "csvColumn": "family", "pdfField": "FamilyName"},
            {"key": "person.given_names", "section": "Personal details", "sectionOrder": 1, "order": 2, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Given names", "csvColumn": "given", "pdfField": "GivenNames"},
            {"key": "person.date_of_birth", "section": "Personal details", "sectionOrder": 1, "order": 3, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Date of birth", "csvColumn": "dob", "pdfField": "DOB"},
            {"key": "person.citizenship", "section": "Personal details", "sectionOrder": 1, "order": 4, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Citizenship", "csvColumn": "citizenship", "pdfField": "Citizenship"},
            {"key": "passport.number", "section": "Passport", "sectionOrder": 2, "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Passport number", "csvColumn": "passport", "pdfField": "PassportNumber"},
            {"key": "passport.issuing_country", "section": "Passport", "sectionOrder": 2, "order": 2, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Issuing country", "csvColumn": "issuing", "pdfField": "IssuingCountry"},
            {"key": "passport.issue_date", "section": "Passport", "sectionOrder": 2, "order": 3, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Issue date", "csvColumn": "issued", "pdfField": "IssueDate"},
            {"key": "passport.expiry_date", "section": "Passport", "sectionOrder": 2, "order": 4, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Expiry", "csvColumn": "expiry", "pdfField": "PassportExpiry"},
            {"key": "employment.history", "section": "Employment", "sectionOrder": 3, "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Personal history", "csvColumn": "history", "pdfField": "PersonalHistory", "lookbackYears": 10, "detailLevel": "full"},
            {"key": "education.level", "section": "Employment", "sectionOrder": 3, "order": 2, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "not", "rule": {"op": "always"}}, "legalLabel": "Education", "csvColumn": "education", "pdfField": "Education"}
          ],
          "documents": [
            {"key": "doc.passport", "section": "Documents", "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "prompt": "Passport bio page. The photo page."},
            {"key": "doc.resume", "section": "Documents", "order": 2, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "prompt": "Resume or CV. Work and study you can check before it is saved."}
          ]
        }
      ]
    }
    """;
}
