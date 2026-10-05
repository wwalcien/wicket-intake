using Intake.Rules;

namespace Intake.Tests;

public class MultiAppTests
{
    private static readonly IReadOnlySet<string> NoDocs = new HashSet<string>();
    private static readonly DateOnly AsOf = new(2026, 10, 5);

    [Fact]
    public void Visitor_and_study_ask_a_shared_key_once()
    {
        var interview = CatalogueRules.Compose(Release(), new[]
        {
            new AppRef("visitor_trv", "visitor"),
            new AppRef("study_permit", "study")
        }, new Dictionary<string, string>(), NoDocs);

        Assert.Equal(1, interview.Questions.Count(question => question.Key == "person.date_of_birth"));
        Assert.Contains(interview.Questions, question => question.Key == "visit.purpose");
        Assert.Contains(interview.Questions, question => question.Key == "study.dli_number");
        var dob = interview.Questions.Single(question => question.Key == "person.date_of_birth");
        Assert.Contains("visitor_trv", dob.Apps!);
        Assert.Contains("study_permit", dob.Apps!);
    }

    [Fact]
    public void The_strictest_lookback_is_kept()
    {
        var interview = CatalogueRules.Compose(Release(), new[]
        {
            new AppRef("work_permit", "work"),
            new AppRef("ee_fsw", "ee")
        }, new Dictionary<string, string>(), NoDocs);

        var history = interview.Questions.Single(question => question.Key == "employment.history");
        Assert.Equal(10, history.LookbackYears);
        Assert.Contains("Cover the last 10 years", history.Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_visitor_visa_and_an_eta_are_blocked()
    {
        var hits = CompatibilityRules.Evaluate(new[] { "visitor_trv", "eta" });
        Assert.Contains(hits, hit => hit.Id == "trv_vs_eta" && hit.Severity == CompatibilityRules.Block);
    }

    [Fact]
    public void Study_with_a_visitor_visa_is_a_note()
    {
        var hits = CompatibilityRules.Evaluate(new[] { "study_permit", "visitor_trv" });
        Assert.Contains(hits, hit => hit.Id == "study_plus_trv_outland" && hit.Severity == CompatibilityRules.Info);
        Assert.DoesNotContain(hits, hit => hit.Severity == CompatibilityRules.Block);
    }

    [Fact]
    public void A_study_purpose_on_a_visitor_file_warns_until_a_study_permit_is_ticked()
    {
        var answers = new Dictionary<string, string> { ["visit.purpose"] = "study" };
        var alone = CompatibilityRules.Evaluate(new[] { "visitor_trv" }, answers);
        Assert.Contains(alone, hit => hit.Id == "visitor_only_vs_study_intent" && hit.Severity == CompatibilityRules.Warn);
        var both = CompatibilityRules.Evaluate(new[] { "visitor_trv", "study_permit" }, answers);
        Assert.DoesNotContain(both, hit => hit.Id == "visitor_only_vs_study_intent");
    }

    [Fact]
    public void A_sponsor_undertaking_on_the_applicant_invite_is_blocked()
    {
        var hits = CompatibilityRules.Evaluate(new[] { "family_sponsor_inland", "sponsor_undertaking" });
        Assert.Contains(hits, hit => hit.Id == "applicant_vs_sponsor_person" && hit.Severity == CompatibilityRules.Block);
    }

    [Fact]
    public void Narrowing_hides_the_extra_question_and_keeps_the_answer()
    {
        var answers = new Dictionary<string, string> { ["study.dli_number"] = "O193456789012" };
        var both = CatalogueRules.Compose(Release(), new[]
        {
            new AppRef("visitor_trv", "visitor"),
            new AppRef("study_permit", "study")
        }, answers, NoDocs);
        Assert.Equal("O193456789012", both.Questions.Single(question => question.Key == "study.dli_number").Value);

        var visitor = CatalogueRules.Compose(Release(), new[] { new AppRef("visitor_trv", "visitor") }, answers, NoDocs);
        Assert.DoesNotContain(visitor.Questions, question => question.Key == "study.dli_number");
        Assert.Equal("O193456789012", answers["study.dli_number"]);

        var apps = ApplicationRules.WithStatus(new[]
        {
            new CaseApp("visitor_trv", ApplicationRules.Active),
            new CaseApp("study_permit", ApplicationRules.Active)
        }, "study_permit", ApplicationRules.Narrowed);
        Assert.Equal(ApplicationRules.Narrowed, apps.Single(app => app.Code == "study_permit").Status);
        Assert.Contains(apps, app => app.Code == "study_permit");
    }

    [Fact]
    public void Exploratory_answers_stay_available_on_the_targeted_compose()
    {
        var answers = new Dictionary<string, string> { ["education.level"] = "bachelors" };
        var exploratory = CatalogueRules.Compose(Release(), new[] { new AppRef("exploratory_pr", "exploratory") }, answers, NoDocs);
        Assert.Equal("bachelors", exploratory.Questions.Single(question => question.Key == "education.level").Value);

        var targeted = CatalogueRules.Compose(Release(), new[]
        {
            new AppRef("ee_cec", "ee"),
            new AppRef("study_permit", "study")
        }, answers, NoDocs);
        Assert.Equal("bachelors", targeted.Questions.Single(question => question.Key == "education.level").Value);
        Assert.Contains(targeted.Questions, question => question.Key == "study.dli_number");
    }

    [Fact]
    public void A_single_applicant_scores_429()
    {
        var score = CrsRules.Score(Single(), AsOf);
        Assert.Equal(429, score.Total);
        Assert.Empty(score.Gaps);
        Assert.Equal(new[] { "Core and human capital", "Spouse", "Skill transferability", "Additional" }, score.Groups.Select(group => group.Name).ToArray());
        Assert.Equal(354, score.Groups[0].Points);
        Assert.Equal(0, score.Groups[1].Points);
        Assert.Equal(75, score.Groups[2].Points);
        Assert.Equal(0, score.Groups[3].Points);
        Assert.Equal(0, score.Groups[3].Lines.Single(line => line.Label == "Arranged employment").Points);
        Assert.Equal(CrsRules.Notice, score.Notice);
        Assert.Equal("2025-03-25", score.Version);
        Assert.Equal("2025-03-25", score.Effective);
        Assert.Contains("crs-criteria.html", score.Source, StringComparison.Ordinal);

        var withoutOffer = new Dictionary<string, string>(Single()) { ["offer.arranged"] = "no" };
        Assert.Equal(429, CrsRules.Score(withoutOffer, AsOf).Total);
    }

    [Fact]
    public void An_applicant_with_a_spouse_scores_430()
    {
        var score = CrsRules.Score(WithSpouse(), AsOf);
        Assert.Equal(430, score.Total);
        Assert.Empty(score.Gaps);
        Assert.Equal(334, score.Groups[0].Points);
        Assert.Equal(20, score.Groups[1].Points);
        Assert.Equal(76, score.Groups[2].Points);
        Assert.Equal(0, score.Groups[3].Points);
        Assert.Equal(12, score.Groups[1].Lines.Single(line => line.Label == "Spouse language").Points);
    }

    [Fact]
    public void Missing_inputs_are_gaps_and_the_total_is_withheld()
    {
        var score = CrsRules.Score(new Dictionary<string, string>(), AsOf);
        Assert.Null(score.Total);
        Assert.Contains(score.Gaps, gap => gap.Contains("Date of birth", StringComparison.Ordinal));
        Assert.Contains(score.Groups.SelectMany(group => group.Lines), line => line.Gap);

        var partialFrench = new Dictionary<string, string>(Single()) { ["language.french_reading"] = "7" };
        var french = CrsRules.Score(partialFrench, AsOf);
        Assert.Null(french.Total);
        Assert.Contains(french.Gaps, gap => gap.Contains("French", StringComparison.Ordinal));
    }

    [Fact]
    public void Pathway_list_does_not_tell_the_client_to_apply()
    {
        var report = PathwayRules.Assess(Single());
        Assert.DoesNotContain("you should apply", report.Notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(report.Candidates, candidate => candidate.Id == "ee_fsw" && candidate.SourceUrl.Contains("canada.ca", StringComparison.Ordinal));
    }

    [Fact]
    public void A_study_program_round_trips_as_a_study_permit()
    {
        var apps = ApplicationRules.FromProgram("study");
        Assert.Equal("study_permit", apps[0].Code);
        Assert.Equal("study_permit", ApplicationRules.Read(ApplicationRules.Write(apps))[0].Code);
    }

    [Fact]
    public void The_applicant_page_does_not_render_the_crs_card()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var form = File.ReadAllText(Path.Combine(root, "src", "Intake.Web", "Pages", "T", "Form.cshtml"));
        var desk = File.ReadAllText(Path.Combine(root, "src", "Intake.Web", "Pages", "T", "Case.cshtml"));
        Assert.DoesNotContain("file.Crs", form, StringComparison.Ordinal);
        Assert.DoesNotContain("Indicative CRS", form, StringComparison.Ordinal);
        Assert.Contains("id=\"crs\"", desk, StringComparison.Ordinal);
        Assert.Contains("file.Crs", desk, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Single() => new()
    {
        ["person.date_of_birth"] = "1997-01-15",
        ["person.marital_status"] = "single",
        ["education.level"] = "bachelors",
        ["education.canadian"] = "none",
        ["language.english_reading"] = "9",
        ["language.english_writing"] = "9",
        ["language.english_listening"] = "9",
        ["language.english_speaking"] = "9",
        ["employment.foreign_years"] = "3",
        ["employment.canadian_years"] = "0",
        ["ties.sibling"] = "no",
        ["pnp.nominated"] = "no",
        ["trades.certificate"] = "no",
        ["offer.arranged"] = "yes"
    };

    private static Dictionary<string, string> WithSpouse() => new()
    {
        ["person.date_of_birth"] = "1994-06-01",
        ["person.marital_status"] = "married",
        ["education.level"] = "masters",
        ["education.canadian"] = "none",
        ["language.english_reading"] = "8",
        ["language.english_writing"] = "8",
        ["language.english_listening"] = "8",
        ["language.english_speaking"] = "8",
        ["employment.foreign_years"] = "1",
        ["employment.canadian_years"] = "1",
        ["spouse.education_level"] = "bachelors",
        ["spouse.language_clb"] = "7",
        ["spouse.canadian_years"] = "0",
        ["ties.sibling"] = "no",
        ["pnp.nominated"] = "no",
        ["trades.certificate"] = "no",
        ["offer.arranged"] = "no"
    };

    private static ReleaseBody Release() => ReleaseCodec.Parse(File.ReadAllText(SeedPath()));

    private static string SeedPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "catalogue", "ca-mvp.release.json"))
        };
        return candidates.First(File.Exists);
    }
}
