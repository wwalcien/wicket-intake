using System.Net;
using System.Text;
using System.Text.Json;
using Intake.Data;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
        Assert.Equal("Uploads come first. A passport or a CV can be read into your answers. You choose on the upload.", home.Line);
        var waiting = ApplicantBoard.Build(interview.Questions, interview.Documents, Array.Empty<StoredName>(), Array.Empty<ApplicantChange>(), null, true);
        Assert.Equal("Some lines from your upload are not in the form yet. Add the ones you want.", waiting.Line);
    }

    [Fact]
    public async Task Accept_persists_document_answers_and_discard_does_not()
    {
        await using var box = await SqlBox.Open(new QuietVision());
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

        var accepted = await box.Desk.ReadIntoFieldsAsync(caseId, DraftRules.PassportDocument);
        Assert.Contains("into the form", accepted);
        var number = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "passport.number");
        Assert.Equal("P1234567", number.Value);
        Assert.Equal("document", number.Origin);
        Assert.True(number.Confirmed);
        var family = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "person.family_name");
        Assert.Equal("Nguyen", family.Value);
        Assert.Equal("applicant", family.Origin);

        Assert.Null(await box.Desk.UploadAsync(caseId, DraftRules.ResumeDocument, "sample-resume.pdf", SampleDocuments.ResumePdf()));
        var filled = await box.Desk.AcceptDraftAsync(caseId, DraftRules.ResumeDocument, true, null, null);
        Assert.Contains("into the form", filled);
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

    [Fact]
    public void A_vision_passport_accepts_a_country_outside_the_short_list()
    {
        var batch = DraftRules.SeePassport("scan.pdf", new DraftRules.PassportSight(
            "DASMARINAS", "SUSAN JANE", "1990-05-04", "ab12 34567", "01 JAN 2020", "2030-01-15", "Australia", ""));
        Assert.Equal("Dasmarinas", Value(batch, "person.family_name"));
        Assert.Equal("Susan Jane", Value(batch, "person.given_names"));
        Assert.Equal("1990-05-04", Value(batch, "person.date_of_birth"));
        Assert.Equal("AB1234567", Value(batch, "passport.number"));
        Assert.Equal("2020-01-01", Value(batch, "passport.issue_date"));
        Assert.Equal("Australia", Value(batch, "person.citizenship"));
        Assert.Equal(DraftRules.High, Confidence(batch, "person.citizenship"));
        Assert.Equal("Australia", Value(batch, "passport.issuing_country"));
        Assert.Equal(DraftRules.Low, Confidence(batch, "passport.issuing_country"));
    }

    [Fact]
    public void An_empty_vision_passport_leaves_every_field_blank()
    {
        var batch = DraftRules.SeePassport("scan.pdf", new DraftRules.PassportSight("", "", null, "  ", null, null, "", null));
        Assert.Empty(batch.Proposals);
        Assert.Equal(DraftRules.BlankFile, batch.Failure);
    }

    [Fact]
    public void A_vision_resume_maps_work_and_leaves_teer_blank()
    {
        var batch = DraftRules.SeeResume("cv.pdf", new DraftRules.ResumeSight(
            new[]
            {
                new DraftRules.HistorySight("work", "2024-01", "present", "Toronto", "Canada", "North Line Cafe", "Cook", "", "", "", "", 40, "paid", "", "")
            },
            "bachelors"));
        var document = HistoryRules.Read(Value(batch, HistoryRules.Key));
        Assert.Contains(document.Entries, item => item.JobTitle == "Cook" && item.Employer == "North Line Cafe" && item.To == "present" && item.Teer is null);
        Assert.Equal("bachelors", Value(batch, "education.level"));
        Assert.Equal(DraftRules.High, Confidence(batch, HistoryRules.Key));
        Assert.Contains("left blank", batch.Proposals.Single(item => item.Key == HistoryRules.Key).Notice);
        var blank = DraftRules.SeeResume("cv.pdf", new DraftRules.ResumeSight(Array.Empty<DraftRules.HistorySight>(), ""));
        Assert.Empty(blank.Proposals);
        Assert.Equal(DraftRules.BlankFile, blank.Failure);
    }

    [Fact]
    public void A_scanned_pdf_yields_its_largest_photo()
    {
        var jpeg = ScanJpeg();
        var png = ScanPng();
        var pdf = new byte[jpeg.Length + png.Length + 16];
        Encoding.ASCII.GetBytes("%PDF-1.4\n").CopyTo(pdf, 0);
        new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }.CopyTo(pdf, 10);
        jpeg.CopyTo(pdf, 14);
        png.CopyTo(pdf, 14 + jpeg.Length);
        var pictures = PagePictures.Collect(pdf);
        Assert.Equal(2, pictures.Count);
        Assert.Equal("image/jpeg", pictures[0].MediaType);
        Assert.True(jpeg.AsSpan().SequenceEqual(pictures[0].Bytes));
        Assert.Equal("image/png", pictures[1].MediaType);
        Assert.True(png.AsSpan().SequenceEqual(pictures[1].Bytes));
        Assert.Equal("image/jpeg", PagePictures.Collect(jpeg)[0].MediaType);
    }

    [Fact]
    public async Task A_missing_vision_key_does_not_call_the_service()
    {
        var handler = new ScriptedHandler(_ => throw new InvalidOperationException("The vision service was called."));
        using var http = new HttpClient(handler);
        var vision = new XaiDocumentVision(http, null, "grok-4.7", NullLogger<XaiDocumentVision>.Instance);
        var batch = await vision.SeeAsync(DraftRules.PassportDocument, "scan.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\n"), CancellationToken.None);
        Assert.NotNull(batch);
        Assert.Equal(DraftRules.MissingVisionKey, batch!.Failure);
        Assert.Empty(batch.Proposals);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_textless_pdf_without_a_photo_is_not_sent()
    {
        var handler = new ScriptedHandler(_ => throw new InvalidOperationException("The vision service was called."));
        using var http = new HttpClient(handler);
        var vision = new XaiDocumentVision(http, "vision-test-key", "grok-4.7", NullLogger<XaiDocumentVision>.Instance);
        var batch = await vision.SeeAsync(DraftRules.PassportDocument, "scan.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\nno image\n"), CancellationToken.None);
        Assert.Equal(DraftRules.NoScanPhoto(DraftRules.PassportDocument), batch!.Failure);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_scan_is_sent_as_an_image_and_mapped_into_fields()
    {
        var jpeg = ScanJpeg();
        var pdf = new byte[jpeg.Length + 12];
        Encoding.ASCII.GetBytes("%PDF-1.4\n").CopyTo(pdf, 0);
        jpeg.CopyTo(pdf, 10);
        var sight = """{"family_name":"Rivera","given_names":"Ana","date_of_birth":"1991-02-03","passport_number":"AB1234567","issue_date":"2020-01-01","expiry_date":"2030-01-01","nationality":"Australia","issuing_country":"Australia"}""";
        var envelope = JsonSerializer.Serialize(new
        {
            output = new object[]
            {
                new
                {
                    type = "message",
                    content = new object[]
                    {
                        new { type = "output_text", text = sight }
                    }
                }
            }
        });
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var vision = new XaiDocumentVision(http, "vision-test-key", "grok-4.7", NullLogger<XaiDocumentVision>.Instance);
        var batch = await vision.SeeAsync(DraftRules.PassportDocument, "scan.pdf", pdf, CancellationToken.None);
        Assert.NotNull(batch);
        Assert.Equal("AB1234567", Value(batch, "passport.number"));
        Assert.Equal("Australia", Value(batch, "person.citizenship"));
        Assert.Equal(DraftRules.High, Confidence(batch, "person.citizenship"));
        Assert.Contains("\"store\":false", handler.Body);
        Assert.Contains("\"model\":\"grok-4.7\"", handler.Body);
        Assert.Contains("\"detail\":\"high\"", handler.Body);
        Assert.Contains("input_image", handler.Body);
        Assert.DoesNotContain("%PDF", handler.Body);
        Assert.NotNull(handler.Request);
        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        Assert.Equal("vision-test-key", handler.Request.Headers.Authorization.Parameter);
        Assert.Equal(new Uri("https://api.x.ai/v1/responses"), handler.Request.RequestUri);
    }

    [Fact]
    public async Task A_vision_error_stays_off_the_form_and_out_of_the_log()
    {
        var jpeg = ScanJpeg();
        var log = new ListLog();
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"error\":{\"message\":\"" + new string('x', 400) + "\"}}", Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var vision = new XaiDocumentVision(http, "vision-test-key", "grok-4.7", log);
        var batch = await vision.SeeAsync(DraftRules.PassportDocument, "scan.jpg", jpeg, CancellationToken.None);
        Assert.Equal(DraftRules.UnreadableScan, batch!.Failure);
        Assert.Empty(batch.Proposals);
        var line = Assert.Single(log.Lines);
        Assert.Contains("401", line);
        Assert.DoesNotContain("data:image", line);
        Assert.True(line.Length < 400);
    }

    [Fact]
    public async Task A_scan_with_no_text_layer_is_read_into_the_form()
    {
        var jpeg = new byte[32];
        jpeg[0] = 0xFF;
        jpeg[1] = 0xD8;
        jpeg[2] = 0xFF;
        await using var box = await SqlBox.Open(new FixedVision());
        var firm = Guid.NewGuid();
        var user = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var json = MiniCatalogue();
        var hash = ReleaseCodec.Hash(json);
        box.Db.Releases.Add(new ReleaseRecord { Hash = hash, Json = json, PublishedAt = DateTimeOffset.UtcNow });
        box.Db.Tenants.Add(new TenantRecord { Id = firm, Slug = "scans", Name = "Scans", SubscriptionStatus = "Active", RepresentsApplicants = true, PolicyVersion = "t" });
        await box.Db.SaveChangesAsync();
        box.Tenant.BindMember(box.Db.Tenants.Single(item => item.Id == firm), user, FirmRole.Applicant);
        box.Db.Cases.Add(Case(caseId, user, hash));
        box.Db.Cases.Add(Case(otherId, user, hash));
        await box.Db.SaveChangesAsync();

        Assert.Null(await box.Desk.UploadAsync(caseId, DraftRules.PassportDocument, "scan.jpg", jpeg));
        var open = await box.Desk.OpenAsync(caseId);
        Assert.Contains(open!.Drafts!, batch => batch.Proposals.Any(item => item.Key == "passport.number" && item.Value == "AB1234567"));
        Assert.Contains(open.Drafts!, batch => batch.Proposals.Any(item => item.Key == "person.citizenship" && item.Value == "Australia" && item.Confidence == DraftRules.High));
        var accepted = await box.Desk.ReadIntoFieldsAsync(caseId, DraftRules.PassportDocument);
        Assert.Contains("into the form", accepted);
        var number = await box.Db.Answers.SingleAsync(item => item.CaseId == caseId && item.Key == "passport.number");
        Assert.Equal("AB1234567", number.Value);
        Assert.Equal("document", number.Origin);
        Assert.True(number.Confirmed);

        Assert.Null(await box.Desk.UploadAsync(otherId, DraftRules.PassportDocument, "scan.jpg", jpeg));
        var reread = await box.Desk.RereadAsync(otherId, DraftRules.PassportDocument);
        Assert.Contains("into the form", reread);
        var again = await box.Db.Answers.SingleAsync(item => item.CaseId == otherId && item.Key == "passport.number");
        Assert.Equal("AB1234567", again.Value);
        Assert.Equal("document", again.Origin);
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

    private static byte[] ScanJpeg()
    {
        var comment = new byte[12000];
        for (var i = 0; i < comment.Length; i++)
            comment[i] = 0x11;
        comment[10] = 0xFF;
        comment[11] = 0xD9;
        using var stream = new MemoryStream();
        stream.Write(new byte[] { 0xFF, 0xD8, 0xFF, 0xFE });
        var length = comment.Length + 2;
        stream.WriteByte((byte)(length >> 8));
        stream.WriteByte((byte)length);
        stream.Write(comment);
        stream.Write(new byte[] { 0xFF, 0xDA, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00 });
        stream.Write(new byte[] { 0x01, 0x02, 0xFF, 0x00, 0x03, 0xFF, 0xD9 });
        return stream.ToArray();
    }

    private static byte[] ScanPng()
    {
        var payload = new byte[9000];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = 0x22;
        using var stream = new MemoryStream();
        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        WriteChunk(stream, "IHDR", new byte[13]);
        WriteChunk(stream, "IDAT", payload);
        WriteChunk(stream, "IEND", Array.Empty<byte>());
        return stream.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        stream.WriteByte((byte)(data.Length >> 24));
        stream.WriteByte((byte)(data.Length >> 16));
        stream.WriteByte((byte)(data.Length >> 8));
        stream.WriteByte((byte)data.Length);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(data);
        stream.Write(new byte[4]);
    }

    private sealed class QuietVision : IDocumentVision
    {
        public Task<DraftRules.Batch?> SeeAsync(string documentKey, string documentName, byte[] content, CancellationToken ct) =>
            throw new InvalidOperationException("The text layer already had fields.");
    }

    private sealed class FixedVision : IDocumentVision
    {
        public Task<DraftRules.Batch?> SeeAsync(string documentKey, string documentName, byte[] content, CancellationToken ct)
        {
            Assert.Equal(DraftRules.PassportDocument, documentKey);
            return Task.FromResult<DraftRules.Batch?>(DraftRules.SeePassport(documentName, new DraftRules.PassportSight(
                "Rivera", "Ana", "1991-02-03", "AB1234567", "2020-01-01", "2030-01-01", "Australia", "Australia")));
        }
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<string, HttpResponseMessage> _reply;
        public int Calls { get; private set; }
        public string Body { get; private set; } = "";
        public HttpRequestMessage? Request { get; private set; }

        public ScriptedHandler(Func<string, HttpResponseMessage> reply) => _reply = reply;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return _reply(Body);
        }
    }

    private sealed class ListLog : ILogger<XaiDocumentVision>
    {
        public List<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
