using Intake.Rules;

namespace Intake.Tests;

public class HistoryTests
{
    private static readonly DateOnly AsOf = new(2026, 10, 5);

    [Fact]
    public void A_gap_longer_than_one_month_is_named()
    {
        var document = new HistoryRules.Document(1, null, new[]
        {
            Entry("home", "homemaker", "2016-10", "2019-02", "Hanoi", "Vietnam"),
            Entry("later", "travel", "2019-09", "present", "Toronto", "Canada")
        });

        var coverage = HistoryRules.Assess(document, 10, AsOf);

        Assert.Equal(new[] { "Missing Mar 2019 to Aug 2019" }, coverage.Gaps);
        Assert.Empty(coverage.Overlaps);
        Assert.False(HistoryRules.IsComplete(HistoryRules.Write(document), 10, AsOf));
        Assert.Contains(coverage.Months, month => month.Key == "2019-03" && month.Kind == "gap");
        Assert.Contains(coverage.Months, month => month.Key == "2019-08" && month.Kind == "gap");
    }

    [Fact]
    public void A_one_month_hole_is_not_a_gap_and_an_overlap_is_allowed()
    {
        var hole = new HistoryRules.Document(1, null, new[]
        {
            Entry("home", "homemaker", "2016-10", "2019-01", "Hanoi", "Vietnam"),
            Entry("later", "travel", "2019-03", "present", "Toronto", "Canada")
        });
        var holeCoverage = HistoryRules.Assess(hole, 10, AsOf);
        Assert.Empty(holeCoverage.Gaps);
        Assert.True(HistoryRules.IsComplete(HistoryRules.Write(hole), 10, AsOf));
        Assert.Contains(holeCoverage.Months, month => month.Key == "2019-02" && month.Kind == "open");

        var overlap = new HistoryRules.Document(1, null, new[]
        {
            Entry("study", "study", "2016-10", "2020-06", "Toronto", "Canada", institution: "Example College", program: "Business", credential: "bachelors", studyLoad: "full"),
            Entry("work", "work", "2019-01", "present", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", teer: "2", hours: 40, paid: "paid")
        });
        var overlapCoverage = HistoryRules.Assess(overlap, 10, AsOf);
        Assert.Equal(new[] { "Overlap Jan 2019 to Jun 2020" }, overlapCoverage.Overlaps);
        Assert.Empty(overlapCoverage.Gaps);
        Assert.True(HistoryRules.IsComplete(HistoryRules.Write(overlap), 10, AsOf));
        Assert.Contains(overlapCoverage.Months, month => month.Key == "2019-01" && month.Kind == "overlap");
    }

    [Fact]
    public void Free_text_stays_attached_when_the_timeline_is_saved()
    {
        const string previous = "Worked at a cafe in Hanoi from 2018 to 2021, then studied.";
        var read = HistoryRules.Read(previous);
        Assert.Equal(previous, read.PreviousText);
        Assert.Empty(read.Entries);

        var saved = HistoryRules.MergePrevious(previous, HistoryRules.Write(new HistoryRules.Document(1, null, new[]
        {
            Entry("work", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", teer: "2", hours: 40, paid: "paid")
        })));
        var again = HistoryRules.Read(saved);
        Assert.Equal(previous, again.PreviousText);
        Assert.Single(again.Entries);
        Assert.Contains("Previous answer. " + previous, HistoryRules.Plain(saved), StringComparison.Ordinal);
    }

    [Fact]
    public void Skilled_years_come_from_entries_and_overlapping_months_count_once()
    {
        var years = HistoryRules.SkilledYears(new[]
        {
            Entry("ca", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", teer: "1", hours: 40, paid: "paid"),
            Entry("ca2", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "Second Shift", jobTitle: "Cook", teer: "2", hours: 35, paid: "paid"),
            Entry("fr", "work", "2021-01", "2023-12", "Lyon", "France", employer: "Atelier", jobTitle: "Baker", teer: "2", hours: 40, paid: "paid")
        }, AsOf);

        Assert.Empty(years.Gaps);
        Assert.Equal(1, years.CanadianYears);
        Assert.Equal(3, years.ForeignYears);

        var partTime = HistoryRules.SkilledYears(new[]
        {
            Entry("pt", "work", "2022-01", "2023-12", "Ottawa", "Canada", employer: "Library", jobTitle: "Clerk", teer: "3", hours: 15, paid: "paid")
        }, AsOf);
        Assert.Equal(1, partTime.CanadianYears);
        Assert.Equal(0, partTime.ForeignYears);
    }

    [Fact]
    public void A_work_entry_without_a_teer_withholds_the_year_count()
    {
        var years = HistoryRules.SkilledYears(new[]
        {
            Entry("ca", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", hours: 40, paid: "paid")
        }, AsOf);

        Assert.Null(years.CanadianYears);
        Assert.Null(years.ForeignYears);
        Assert.Contains(years.Gaps, gap => gap.Contains("Toronto", StringComparison.Ordinal) && gap.Contains("TEER", StringComparison.Ordinal));
    }

    [Fact]
    public void Crs_reads_one_canadian_year_and_three_foreign_years_from_the_timeline()
    {
        var answers = new Dictionary<string, string>
        {
            ["person.date_of_birth"] = "1997-01-15",
            ["person.marital_status"] = "single",
            ["education.level"] = "bachelors",
            ["education.canadian"] = "none",
            ["language.english_reading"] = "9",
            ["language.english_writing"] = "9",
            ["language.english_listening"] = "9",
            ["language.english_speaking"] = "9",
            ["employment.foreign_years"] = "0",
            ["employment.canadian_years"] = "0",
            ["ties.sibling"] = "no",
            ["pnp.nominated"] = "no",
            ["trades.certificate"] = "no",
            ["offer.arranged"] = "no",
            [HistoryRules.Key] = HistoryRules.Write(new HistoryRules.Document(1, null, new[]
            {
                Entry("ca", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", teer: "1", hours: 40, paid: "paid"),
                Entry("fr", "work", "2021-01", "2023-12", "Lyon", "France", employer: "Atelier", jobTitle: "Baker", teer: "2", hours: 40, paid: "paid")
            }))
        };

        var score = CrsRules.Score(answers, AsOf);

        Assert.Empty(score.Gaps);
        Assert.Equal(482, score.Total);
        Assert.Equal(40, score.Groups[0].Lines.Single(line => line.Label == "Canadian work experience").Points);
        Assert.Equal(50, score.Groups[2].Lines.Single(line => line.Label == "Foreign work and language").Points);
        Assert.Equal("1", HistoryRules.Fact(answers, "employment.canadian_years", AsOf));
        Assert.Equal("3", HistoryRules.Fact(answers, "employment.foreign_years", AsOf));
    }

    [Fact]
    public void Visitor_and_schedule_a_exports_carry_the_personal_history_line()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var history = HistoryRules.Write(new HistoryRules.Document(1, null, new[]
        {
            Entry("ca", "work", "2024-01", "2024-12", "Toronto", "Canada", employer: "North Line", jobTitle: "Cook", teer: "1", hours: 40, paid: "paid")
        }));
        var answers = new Dictionary<string, string> { [HistoryRules.Key] = history };
        var visitor = CatalogueRules.Project(release, "visitor", answers, new HashSet<string>()).Single(form => form.FormCode == "IMM5257");
        var schedule = CatalogueRules.Project(release, "ee", answers, new HashSet<string>()).Single(form => form.FormCode == "IMM5669");
        Assert.Equal("PersonalHistory", visitor.Fields.Single(field => field.Key == HistoryRules.Key).PdfField);
        Assert.Contains("North Line", visitor.Fields.Single(field => field.Key == HistoryRules.Key).Value, StringComparison.Ordinal);
        Assert.Contains("North Line", schedule.Fields.Single(field => field.Key == HistoryRules.Key).Value, StringComparison.Ordinal);
        Assert.Contains(CatalogueRules.Compose(release, "study", answers, new HashSet<string>()).Questions, question => question.Key == HistoryRules.Key);
    }

    private static HistoryRules.Entry Entry(
        string id,
        string type,
        string from,
        string to,
        string city,
        string country,
        string? employer = null,
        string? jobTitle = null,
        string? teer = null,
        int? hours = null,
        string? paid = null,
        string? institution = null,
        string? program = null,
        string? credential = null,
        string? studyLoad = null) =>
        new(id, type, from, to, city, country, employer, jobTitle, null, teer, hours, paid, institution, program, credential, studyLoad, null);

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
