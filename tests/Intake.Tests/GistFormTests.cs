using System.Text;
using Intake.Rules;

namespace Intake.Tests;

public class GistFormTests
{
    private static readonly DateOnly Day = new(2026, 10, 4);

    [Fact]
    public void An_adult_visitor_needs_5257_5645_and_5476_and_5707_only_when_chosen()
    {
        var adult = new Dictionary<string, string>
        {
            ["person.date_of_birth"] = "1992-03-14",
            ["person.family_name"] = "Nguyen"
        };
        var release = Release();
        var emptyRep = new Dictionary<string, string>();
        var standard = FormRules.Progress(release, "visitor", adult, emptyRep, true, Day);
        Assert.Equal(new[] { "IMM5257", "IMM5645", "IMM5476" }, standard.Select(form => form.Code).ToArray());

        var leftover = new Dictionary<string, string>(adult) { ["family.package"] = "5707" };
        var ignored = FormRules.Progress(release, "visitor", leftover, emptyRep, true, Day, "5645");
        Assert.Equal(new[] { "IMM5257", "IMM5645", "IMM5476" }, ignored.Select(form => form.Code).ToArray());

        var swapped = FormRules.Progress(release, "visitor", adult, emptyRep, true, Day, "5707");
        Assert.Equal(new[] { "IMM5257", "IMM5707", "IMM5476" }, swapped.Select(form => form.Code).ToArray());

        var child = new Dictionary<string, string>(adult) { ["person.date_of_birth"] = "2015-01-01" };
        var minor = FormRules.Progress(release, "visitor", child, emptyRep, true, Day);
        Assert.Equal(new[] { "IMM5257", "IMM5476" }, minor.Select(form => form.Code).ToArray());

        var unrepresented = FormRules.Progress(release, "study", adult, emptyRep, false, Day);
        Assert.Equal(new[] { "IMM1294", "IMM5645" }, unrepresented.Select(form => form.Code).ToArray());
        Assert.Contains(standard.Single(form => form.Code == "IMM5476").Missing, gap => gap.Key == "representation.signature_date");
        Assert.DoesNotContain(standard.Single(form => form.Code == "IMM5257").Missing, gap => gap.Key == "person.family_name");
    }

    [Fact]
    public void The_gist_repeats_answered_facts_and_drops_an_invented_brother()
    {
        var answers = new Dictionary<string, string>
        {
            ["person.given_names"] = "Mei",
            ["person.family_name"] = "Nguyen",
            ["person.date_of_birth"] = "1992-03-14",
            ["person.citizenship"] = "Vietnam",
            ["person.marital_status"] = "single"
        };
        var gist = GistRules.FromAnswers("visitor", answers, Day, "Draft", new[] { "person.email" });
        Assert.Contains("Mei Nguyen is a 34-year-old Vietnamese citizen, single, hoping to visit.", gist.Text);
        Assert.Contains("The file is still a draft.", gist.Text);
        Assert.Contains("We're still missing the email address.", gist.Text);
        Assert.Contains("I'd start with the email address.", gist.Text);
        Assert.DoesNotContain("person.email", gist.Text);
        Assert.DoesNotContain("Spouse", gist.Text);

        var poisoned = new ClientGist("", new[]
        {
            new GistClause("person.family_name", "Family name Nguyen and a brother in Toronto."),
            new GistClause("person.family_name", "Family name Nguyen.")
        });
        var clean = GistRules.KeepGrounded(poisoned, new Dictionary<string, string> { ["person.family_name"] = "Nguyen" }, Day);
        Assert.Equal("Family name Nguyen.", clean.Text);
        Assert.DoesNotContain("Toronto", clean.Text);

        var risk = new Suggestion(Severity.Risk, "Passport expiry is in the past", "Expired.", new[] { new Citation("answer", "passport.expiry_date", "2020-01-01") });
        var withRisk = new Dictionary<string, string>(answers)
        {
            ["passport.expiry_date"] = "2020-01-01",
            ["address.country"] = "Vietnam",
            ["study.school_name"] = "Example College",
            ["study.province"] = "ON"
        };
        var missing = new[]
        {
            "person.sex",
            "person.country_of_birth",
            "family.mother_name",
            "correspondence.language",
            "representation.consent",
            "representation.signature_date",
            "person.email",
            "person.phone"
        };
        var reviewer = GistRules.FromAnswers("study", withRisk, Day, "ChangesRequested", missing, new[] { risk }, BriefingVoice.Reviewer);
        Assert.Contains("Mei Nguyen is a 34-year-old Vietnamese citizen living in Vietnam, single, hoping to study at Example College in Ontario.", reviewer.Text);
        Assert.Contains("The file is waiting on changes.", reviewer.Text);
        Assert.Contains("The main concern is the passport, which expired on 1 January 2020, so a new one is needed before filing.", reviewer.Text);
        Assert.Contains("The review also raised 1 risk and 0 warnings.", reviewer.Text);
        Assert.Contains("We're still missing sex, country of birth, mother's name, preferred language, and consent and signature date for the representative form, plus 2 more.", reviewer.Text);
        Assert.Contains("I'd start with the passport.", reviewer.Text);
        Assert.DoesNotContain("passport.expiry_date", reviewer.Text);
        Assert.DoesNotContain("person.sex", reviewer.Text);
        Assert.DoesNotContain("Toronto", reviewer.Text);
        Assert.DoesNotContain(" she ", " " + reviewer.Text + " ");
        Assert.DoesNotContain(" her ", " " + reviewer.Text + " ");
        Assert.Equal(3, reviewer.Text.Split("\n\n", StringSplitOptions.None).Length);

        var invented = new ClientGist("", new[] { new GistClause("who|person.given_names|person.family_name", "Mei Nguyen has a brother in Toronto.") });
        var dropped = GistRules.KeepGrounded(invented, withRisk, Day, missing, new[] { risk }, "study", "ChangesRequested");
        Assert.Equal("", dropped.Text);
    }

    [Fact]
    public void The_passport_card_is_a_risk_when_the_expiry_flag_cites_it()
    {
        var questions = new[]
        {
            new AskedQuestion("person.family_name", "Personal details", 1, 1, "Family name, exactly as it appears on the passport", AnswerKind.Text, true, "Nguyen", Array.Empty<string>()),
            new AskedQuestion("passport.expiry_date", "Passport", 2, 1, "Date the passport expires.", AnswerKind.Date, true, "2020-01-01", Array.Empty<string>())
        };
        var risk = new Suggestion(Severity.Risk, "Passport expiry is in the past", "Expired.", new[] { new Citation("answer", "passport.expiry_date", "2020-01-01") });
        var board = BoardRules.Build(questions, Array.Empty<AskedDocument>(), Array.Empty<StoredName>(), Array.Empty<FormProgress>(), new[] { risk }, new Dictionary<string, string>(), true, "ChangesRequested", 2, 2);
        var passport = board.Cards.Single(card => card.Id == "passport");
        Assert.Equal(BoardTone.Risk, passport.Tone);
        Assert.Equal("Risk", passport.ToneLabel);
        Assert.Equal("2020-01-01", passport.Fields.Single().Value);
        Assert.Equal(BoardTone.Complete, board.Cards.Single(card => card.Id == "applicant").Tone);
        Assert.Equal(BoardTone.Missing, board.Cards.Single(card => card.Id == "finances").Tone);
        Assert.Equal("Not started", board.Cards.Single(card => card.Id == "finances").ToneLabel);
        Assert.Equal(100, board.Health.Readiness);
    }

    [Fact]
    public void A_single_answer_warning_lands_on_that_field()
    {
        var passport = new Suggestion(Severity.Risk, "Passport expiry is in the past", "Expired.", new[] { new Citation("answer", "passport.expiry_date", "2020-01-01") });
        var dates = new Suggestion(Severity.Risk, "Dates are in an impossible order", "Order.", new[]
        {
            new Citation("answer", "visit.arrival_date", "2026-12-01"),
            new Citation("answer", "visit.departure_date", "2026-01-01")
        });
        var document = new Suggestion(Severity.Warning, "Required document is missing", "Missing.", new[] { new Citation("document", "doc.passport", "missing") });
        Assert.Equal("passport.expiry_date", ReviewPlacement.SingleAnswerKey(passport));
        Assert.Null(ReviewPlacement.SingleAnswerKey(dates));
        Assert.Null(ReviewPlacement.SingleAnswerKey(document));
    }

    [Fact]
    public void The_field_plan_carries_Nguyen_and_skips_the_hidden_spouse()
    {
        var answers = new Dictionary<string, string>
        {
            ["person.family_name"] = "Nguyen",
            ["person.date_of_birth"] = "1992-03-14",
            ["person.marital_status"] = "single"
        };
        var representative = new Dictionary<string, string> { ["representative.name"] = "Rita Chen" };
        var plan = FormRules.Plan(Release(), "visitor", "IMM5257", answers, representative, true, Day);
        Assert.NotNull(plan);
        Assert.Equal("desktop-agent", plan!.FillMode);
        Assert.Equal("xfa", plan.PdfKind);
        Assert.Contains("Do not submit the form.", plan.Instruction);
        var name = plan.Steps.Single(step => step.Key == "person.family_name");
        Assert.Equal("Nguyen", name.Value);
        Assert.Equal("FamilyName", name.PdfField);
        Assert.DoesNotContain(plan.Steps, step => step.Key == "spouse.family_name");
        var representativePlan = FormRules.Plan(Release(), "visitor", "IMM5476", answers, representative, true, Day);
        Assert.Equal("Rita Chen", representativePlan!.Steps.Single(step => step.Key == "representative.name").Value);
        var exported = CatalogueRules.Json(CatalogueRules.Project(
            Release(), "visitor", answers, new HashSet<string>(), Day, true, representative)
            .Single(form => form.FormCode == "IMM5476"));
        Assert.Contains("Rita Chen", exported);
        var sheet = Encoding.ASCII.GetString(DataSheet.Pdf(plan));
        Assert.StartsWith("%PDF", sheet);
        Assert.Contains("Nguyen", sheet);
        Assert.Contains("IMM5257", sheet);
    }

    [Fact]
    public void The_applicant_home_follows_the_program_and_ignores_review_flags()
    {
        var answers = new Dictionary<string, string>
        {
            ["person.given_names"] = "Mei",
            ["person.family_name"] = "Nguyen",
            ["person.date_of_birth"] = "1992-03-14",
            ["person.citizenship"] = "Vietnam",
            ["address.country"] = "Vietnam",
            ["person.marital_status"] = "single",
            ["passport.expiry_date"] = "2020-01-01",
            ["study.school_name"] = "Example College",
            ["study.province"] = "ON"
        };
        var study = CatalogueRules.Compose(Release(), "study", answers, new HashSet<string>(), Day, true);
        var change = new ApplicantChange(Guid.NewGuid(), "study.dli_number", "Add the DLI number.", "Open");
        var home = ApplicantBoard.Build(study.Questions, study.Documents, Array.Empty<StoredName>(), new[] { change });
        var ids = home.Sections.Select(section => section.Id).ToArray();
        Assert.Equal(new[] { "documents", "applicant", "passport", "family", "education", "representative" }, ids);
        Assert.Equal("Start with documents", home.Sections[0].Title);
        Assert.DoesNotContain("flags", ids);
        Assert.DoesNotContain("travel", ids);
        Assert.DoesNotContain("finances", ids);
        var education = home.Sections.Single(section => section.Id == "education");
        Assert.Equal(ApplicantPace.ChangesRequested, education.Pace);
        Assert.Equal("Changes requested", education.PaceLabel);
        Assert.Equal("The firm asked for a change. Next up: Education and work.", home.Line);
        Assert.DoesNotContain("Risk", home.Line);
        Assert.DoesNotContain("passport.expiry_date", home.Line);
        var documents = home.Sections.Single(section => section.Id == "documents");
        Assert.Equal(0, documents.Answered);
        Assert.True(documents.Total > 0);
        Assert.Equal(ApplicantPace.NotStarted, documents.Pace);
        Assert.Equal(ApplicantPace.InProgress, home.Sections.Single(section => section.Id == "passport").Pace);

        var visitorAnswers = new Dictionary<string, string>
        {
            ["person.given_names"] = "Mei",
            ["person.family_name"] = "Nguyen",
            ["person.date_of_birth"] = "1992-03-14",
            ["visit.purpose"] = "tourism"
        };
        var visitor = CatalogueRules.Compose(Release(), "visitor", visitorAnswers, new HashSet<string>(), Day, false);
        var visitorHome = ApplicantBoard.Build(visitor.Questions, visitor.Documents, Array.Empty<StoredName>(), Array.Empty<ApplicantChange>());
        Assert.Equal("documents", visitorHome.Sections[0].Id);
        Assert.Equal("Uploads come first. A passport or a CV can be read into your answers. You choose on the upload.", visitorHome.Line);
        Assert.Contains(visitorHome.Sections, section => section.Id == "travel");
        Assert.DoesNotContain(visitorHome.Sections, section => section.Id == "representative");
        Assert.DoesNotContain(visitorHome.Sections, section => section.Id == "education" && section.Fields.Any(field => field.Key.StartsWith("study.")));
    }

    [Fact]
    public void Next_moves_through_a_section_then_into_the_next_one()
    {
        var questions = new List<AskedQuestion>();
        for (var i = 0; i < 5; i++)
            questions.Add(new AskedQuestion("person.field_" + i, "Personal details", 1, i, "Field " + i, AnswerKind.Text, true, null, Array.Empty<string>()));
        questions.Add(new AskedQuestion("passport.number", "Passport", 2, 1, "Passport number", AnswerKind.Text, true, null, Array.Empty<string>()));
        var home = ApplicantBoard.Build(questions, Array.Empty<AskedDocument>(), Array.Empty<StoredName>(), Array.Empty<ApplicantChange>());
        var applicant = home.Sections.Single(section => section.Id == "applicant");
        Assert.Equal(2, ApplicantBoard.PageCount(applicant));
        Assert.Equal(4, ApplicantBoard.Page(applicant, 0).Count);
        Assert.Single(ApplicantBoard.Page(applicant, 1));
        Assert.Equal(("applicant", 1), ApplicantBoard.Move(home, "applicant", 0, 1));
        Assert.Equal(("passport", 0), ApplicantBoard.Move(home, "applicant", 1, 1));
        Assert.Equal((null, 0), ApplicantBoard.Move(home, "passport", 0, 1));
        Assert.Equal(("applicant", 1), ApplicantBoard.Move(home, "passport", 0, -1));
        Assert.Contains("Next up: Applicant.", home.Line);
    }

    [Fact]
    public void The_applicant_is_not_asked_which_family_form()
    {
        var release = Release();
        var answers = new Dictionary<string, string>
        {
            ["person.date_of_birth"] = "1992-03-14",
            ["family.package"] = "5707"
        };
        var interview = CatalogueRules.Compose(release, "visitor", answers, new HashSet<string>(), Day, true, "5707");
        Assert.DoesNotContain(interview.Questions, question => question.Key == "family.package");
        Assert.DoesNotContain(interview.Questions, question => question.Prompt.Contains("Guide", StringComparison.Ordinal));
        Assert.DoesNotContain(interview.Questions, question => question.Prompt.Contains("IMM", StringComparison.Ordinal));
        Assert.DoesNotContain(interview.Questions, question => question.Prompt.Contains("the applicant", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Guide 5256", interview.Disclaimer);
        Assert.Contains("Your mother's family name", interview.Questions.Single(question => question.Key == "family.mother_name").Prompt);
        Assert.Contains("Your father's family name", interview.Questions.Single(question => question.Key == "family.father_name").Prompt);

        var study = CatalogueRules.Compose(release, "study", answers, new HashSet<string>(), Day, true, "5645");
        Assert.DoesNotContain(study.Questions, question => question.Key == "family.package");
        Assert.DoesNotContain(study.Questions, question => question.Prompt.Contains("Guide", StringComparison.Ordinal));
        Assert.DoesNotContain(study.Questions, question => question.Prompt.Contains("IMM", StringComparison.Ordinal));

        var package = FormRules.Progress(release, "visitor", answers, new Dictionary<string, string>(), true, Day, "5707");
        Assert.Contains(package, form => form.Code == "IMM5707");
        Assert.DoesNotContain(package, form => form.Code == "IMM5645");
        var standard = FormRules.Progress(release, "visitor", answers, new Dictionary<string, string>(), true, Day, "5645");
        Assert.Contains(standard, form => form.Code == "IMM5645");
        Assert.DoesNotContain(standard, form => form.Code == "IMM5707");
        Assert.DoesNotContain(standard.SelectMany(form => form.Missing), gap => gap.Key == "family.package");
        var plan = FormRules.Plan(release, "visitor", "IMM5707", answers, new Dictionary<string, string>(), true, Day, "5707");
        Assert.NotNull(plan);
        Assert.DoesNotContain(plan!.Steps, step => step.Key == "family.package");
    }

    [Fact]
    public void Xfa_bytes_stay_out_of_the_acroform_path()
    {
        Assert.Equal("xfa", PdfKinds.Classify(Encoding.ASCII.GetBytes("%PDF-1.4 /XFA <<>>")));
        Assert.Equal("acroform", PdfKinds.Classify(Encoding.ASCII.GetBytes("%PDF-1.4 /AcroForm <<>>")));
    }

    private static ReleaseBody Release()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "catalogue", "ca-mvp.release.json"))
        };
        return ReleaseCodec.Parse(File.ReadAllText(candidates.First(File.Exists)));
    }
}
