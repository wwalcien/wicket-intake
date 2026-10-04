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

        var chosen = new Dictionary<string, string>(adult) { ["family.package"] = "5707" };
        var swapped = FormRules.Progress(release, "visitor", chosen, emptyRep, true, Day);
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
        Assert.Contains("Given names Mei.", gist.Text);
        Assert.Contains("Family name Nguyen.", gist.Text);
        Assert.Contains("Age 34, date of birth 1992-03-14.", gist.Text);
        Assert.Contains("Citizenship Vietnam.", gist.Text);
        Assert.Contains("Marital status single.", gist.Text);
        Assert.Contains("Applying for a visitor visa.", gist.Text);
        Assert.Contains("The file is Draft.", gist.Text);
        Assert.Contains("Still needed person.email.", gist.Text);
        Assert.DoesNotContain("Spouse", gist.Text);

        var poisoned = new ClientGist("", new[]
        {
            new GistClause("person.family_name", "Family name Nguyen and a brother in Toronto."),
            new GistClause("person.family_name", "Family name Nguyen.")
        });
        var clean = GistRules.KeepGrounded(poisoned, new Dictionary<string, string> { ["person.family_name"] = "Nguyen" }, Day);
        Assert.Equal("Family name Nguyen.", clean.Text);
        Assert.DoesNotContain("Toronto", clean.Text);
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
