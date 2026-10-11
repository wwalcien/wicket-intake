using System.Text.Json;
using Intake.Rules;

namespace Intake.Tests;

public class CatalogueTests
{
    private static readonly IReadOnlySet<string> NoDocs = new HashSet<string>();

    [Fact]
    public void Shared_family_name_is_asked_once_and_exported_on_both_forms()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var answers = new Dictionary<string, string> { ["person.family_name"] = "Nguyen" };

        var visitor = CatalogueRules.Compose(release, "visitor", answers, NoDocs);
        var study = CatalogueRules.Compose(release, "study", answers, NoDocs);
        Assert.Equal(1, visitor.Questions.Count(q => q.Key == "person.family_name"));
        Assert.Equal(1, study.Questions.Count(q => q.Key == "person.family_name"));
        Assert.Equal("Nguyen", visitor.Questions.Single(q => q.Key == "person.family_name").Value);
        Assert.Equal("Nguyen", study.Questions.Single(q => q.Key == "person.family_name").Value);

        var visa = CatalogueRules.Project(release, "visitor", answers, NoDocs).Single(form => form.FormCode == "IMM5257");
        var permit = CatalogueRules.Project(release, "study", answers, NoDocs).Single(form => form.FormCode == "IMM1294");
        Assert.Equal("IMM5257", visa.FormCode);
        Assert.Equal("IMM1294", permit.FormCode);
        Assert.Equal("Nguyen", Field(visa, "person.family_name").Value);
        Assert.Equal("Nguyen", Field(permit, "person.family_name").Value);
        Assert.Equal("FamilyName", Field(visa, "person.family_name").PdfField);
        Assert.Equal("FamilyName", Field(permit, "person.family_name").PdfField);
    }

    [Fact]
    public void Two_forms_in_one_program_ask_a_shared_key_once()
    {
        var json = """
        {
          "jurisdiction": "CA",
          "label": "dedupe",
          "provisional": true,
          "disclaimer": "test",
          "questions": [
            {"key": "person.family_name", "kind": "text", "prompt": "Family name"}
          ],
          "forms": [
            {
              "code": "IMM5257",
              "program": "visitor",
              "title": "Visitor",
              "questions": [
                {"key": "person.family_name", "section": "Personal details", "sectionOrder": 1, "order": 2, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Family name", "csvColumn": "family_name", "pdfField": "FamilyName"}
              ],
              "documents": []
            },
            {
              "code": "IMMID",
              "program": "visitor",
              "title": "Identity",
              "questions": [
                {"key": "person.family_name", "section": "Identity", "sectionOrder": 1, "order": 1, "visibleWhen": {"op": "always"}, "requiredWhen": {"op": "always"}, "legalLabel": "Family name", "csvColumn": "family_name", "pdfField": "FamilyName"}
              ],
              "documents": []
            }
          ]
        }
        """;
        var release = ReleaseCodec.Parse(json);
        var interview = CatalogueRules.Compose(release, "visitor", new Dictionary<string, string>(), NoDocs);
        Assert.Equal(new[] { "person.family_name" }, interview.Questions.Select(q => q.Key).ToArray());
        var exports = CatalogueRules.Project(release, "visitor", new Dictionary<string, string> { ["person.family_name"] = "Nguyen" }, NoDocs);
        Assert.Equal(2, exports.Count);
        Assert.All(exports, export => Assert.Equal("Nguyen", export.Fields.Single().Value));
    }

    [Fact]
    public void A_later_release_keeps_the_old_wording_on_the_pinned_hash()
    {
        var original = File.ReadAllText(SeedPath());
        var revised = original.Replace("Family name, exactly as it appears on the passport.", "Surname on the passport.", StringComparison.Ordinal);
        var oldHash = ReleaseCodec.Hash(original);
        var newHash = ReleaseCodec.Hash(revised);
        Assert.NotEqual(oldHash, newHash);

        var pinned = ReleaseCodec.Parse(original);
        var latest = ReleaseCodec.Parse(revised);
        var answers = new Dictionary<string, string> { ["person.family_name"] = "Nguyen" };
        var fromPin = CatalogueRules.Compose(pinned, "visitor", answers, NoDocs);
        var fromLatest = CatalogueRules.Compose(latest, "visitor", answers, NoDocs);
        Assert.Equal("Family name, exactly as it appears on the passport.", fromPin.Questions.Single(q => q.Key == "person.family_name").Prompt);
        Assert.Equal("Surname on the passport.", fromLatest.Questions.Single(q => q.Key == "person.family_name").Prompt);
        Assert.Equal("Nguyen", CatalogueRules.Project(pinned, "study", answers, NoDocs).Single(form => form.FormCode == "IMM1294").Fields.Single(f => f.Key == "person.family_name").Value);
        Assert.Equal("Nguyen", CatalogueRules.Project(latest, "study", answers, NoDocs).Single(form => form.FormCode == "IMM1294").Fields.Single(f => f.Key == "person.family_name").Value);
    }

    [Fact]
    public void Spouse_questions_appear_only_when_married_or_common_law()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var single = new Dictionary<string, string> { ["person.marital_status"] = "single" };
        var married = new Dictionary<string, string> { ["person.marital_status"] = "married" };

        var hidden = CatalogueRules.Compose(release, "visitor", single, NoDocs);
        var shown = CatalogueRules.Compose(release, "study", married, NoDocs);
        Assert.DoesNotContain(hidden.Questions, q => q.Key == "spouse.family_name");
        var spouse = shown.Questions.Single(q => q.Key == "spouse.family_name");
        Assert.True(spouse.Required);
        Assert.Contains("spouse.family_name", CatalogueRules.Missing(shown));

        var visa = CatalogueRules.Project(release, "visitor", single, NoDocs);
        Assert.All(visa, export => Assert.DoesNotContain(export.Fields, field => field.Key == "spouse.family_name"));
    }

    [Fact]
    public void Tourism_asks_for_funds_and_a_family_visit_asks_for_the_host()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var tourism = CatalogueRules.Compose(release, "visitor", new Dictionary<string, string> { ["visit.purpose"] = "tourism" }, NoDocs);
        var family = CatalogueRules.Compose(release, "visitor", new Dictionary<string, string> { ["visit.purpose"] = "family" }, new HashSet<string>());
        Assert.Contains(tourism.Questions, q => q.Key == "visit.funds_cad" && q.Required);
        Assert.DoesNotContain(tourism.Questions, q => q.Key == "visit.host_name");
        Assert.Contains(tourism.Documents, d => d.Key == "doc.funds" && d.Required);
        Assert.Contains(family.Questions, q => q.Key == "visit.host_name" && q.Required);
        Assert.DoesNotContain(family.Documents, d => d.Key == "doc.funds");
        Assert.Contains(family.Documents, d => d.Key == "doc.invitation");
    }

    [Fact]
    public void Quebec_study_asks_for_a_caq_and_other_provinces_do_not()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var ontario = CatalogueRules.Compose(release, "study", new Dictionary<string, string> { ["study.province"] = "ON" }, NoDocs);
        var quebec = CatalogueRules.Compose(release, "study", new Dictionary<string, string> { ["study.province"] = "QC" }, NoDocs);
        Assert.DoesNotContain(ontario.Questions, q => q.Key == "study.caq_number");
        Assert.DoesNotContain(ontario.Documents, d => d.Key == "doc.caq");
        Assert.Contains(quebec.Questions, q => q.Key == "study.caq_number" && q.Required);
        Assert.Contains(quebec.Documents, d => d.Key == "doc.caq" && d.Required);
    }

    [Fact]
    public void Json_export_carries_the_pdf_field_name()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var answers = new Dictionary<string, string> { ["person.family_name"] = "Nguyen" };
        var json = CatalogueRules.Json(CatalogueRules.Project(release, "visitor", answers, NoDocs).Single(form => form.FormCode == "IMM5257"));
        using var doc = JsonDocument.Parse(json);
        var field = doc.RootElement.GetProperty("fields").EnumerateArray().Single(item => item.GetProperty("key").GetString() == "person.family_name");
        Assert.Equal("Nguyen", field.GetProperty("value").GetString());
        Assert.Equal("FamilyName", field.GetProperty("pdfField").GetString());
        Assert.Equal("IMM5257", doc.RootElement.GetProperty("form").GetString());
        Assert.True(doc.RootElement.GetProperty("provisional").GetBoolean());
    }

    [Fact]
    public void Identity_is_added_only_when_the_file_has_no_passport_slot()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var empty = new Dictionary<string, string>();
        Assert.Contains(CatalogueRules.FormsFor(release, "family", empty), form => form.Code == "IDENTITY");
        Assert.Contains(CatalogueRules.FormsFor(release, "work", empty), form => form.Code == "IDENTITY");
        Assert.Contains(CatalogueRules.FormsFor(release, "ee", empty), form => form.Code == "IDENTITY");
        Assert.Contains(CatalogueRules.FormsFor(release, "pnp", empty), form => form.Code == "IDENTITY");
        Assert.Contains(CatalogueRules.FormsFor(release, "aip", empty), form => form.Code == "IDENTITY");
        Assert.Contains(CatalogueRules.FormsFor(release, "rural", empty), form => form.Code == "IDENTITY");
        Assert.DoesNotContain(CatalogueRules.FormsFor(release, "visitor", empty), form => form.Code == "IDENTITY");
        Assert.DoesNotContain(CatalogueRules.FormsFor(release, "study", empty), form => form.Code == "IDENTITY");
        Assert.DoesNotContain(CatalogueRules.FormsFor(release, "exploratory", empty), form => form.Code == "IDENTITY");

        var family = CatalogueRules.Compose(release, "family", empty, NoDocs);
        Assert.Contains(family.Documents, document => document.Key == "doc.passport");
        Assert.Contains(family.Questions, question => question.Key == "passport.number");
        var visitor = CatalogueRules.Compose(release, "visitor", empty, NoDocs);
        Assert.Equal(1, visitor.Documents.Count(document => document.Key == "doc.passport"));
        var mixed = CatalogueRules.Compose(
            release,
            new[] { new AppRef("visitor_trv", "visitor"), new AppRef("family_sponsor_outland", "family") },
            empty,
            NoDocs);
        Assert.Equal(1, mixed.Documents.Count(document => document.Key == "doc.passport"));
    }

    private static ExportField Field(FormExport export, string key) => export.Fields.Single(field => field.Key == key);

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
