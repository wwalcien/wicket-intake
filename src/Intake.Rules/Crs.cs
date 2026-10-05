namespace Intake.Rules;

public sealed record CrsLine(string Label, int? Points, bool Gap);

public sealed record CrsGroup(string Name, int? Points, IReadOnlyList<CrsLine> Lines);

public sealed record CrsEstimate(
    string Version,
    string Effective,
    string Source,
    string Notice,
    string JobOfferNote,
    int? Total,
    IReadOnlyList<CrsGroup> Groups,
    IReadOnlyList<string> Gaps);

public static class CrsRules
{
    public const string Version = "2025-03-25";
    public const string Effective = "2025-03-25";
    public const string Source = "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/check-score/crs-criteria.html";
    public const string Notice = "Indicative only, verify with the official CRS tool.";
    public const string JobOfferNote = "Arranged employment points were removed on 25 March 2025. A job offer on file adds no CRS points.";

    public static CrsEstimate Score(IReadOnlyDictionary<string, string> answers, DateOnly asOf)
    {
        var gaps = new List<string>();
        var withSpouse = Married(answers, gaps);
        var age = Age(answers, asOf, gaps);
        var education = EducationFromHistory(answers, gaps);
        var first = FirstLanguage(answers, gaps);
        var second = SecondLanguage(answers, withSpouse == true);
        var (canadianYears, foreignYears) = WorkYears(answers, asOf, gaps);
        int? spouseEducation = withSpouse == true ? Education(answers, gaps, "spouse.education_level", "Spouse education") : null;
        var spouseLanguage = withSpouse == true ? OptionalInt(answers, "spouse.language_clb", "Spouse language", gaps) : null;
        var spouseCanadian = withSpouse == true ? Years(answers, "spouse.canadian_years", "Spouse Canadian work", gaps) : null;
        var canadianStudy = Choice(answers, "education.canadian", "Canadian study", gaps);
        var sibling = YesNo(answers, "ties.sibling", "Sibling in Canada", gaps);
        var nominated = YesNo(answers, "pnp.nominated", "Provincial nomination", gaps);
        var certificate = YesNo(answers, "trades.certificate", "Certificate of qualification", gaps);

        int? agePoints = age is null || withSpouse is null ? null : AgePoints(age.Value, withSpouse.Value);
        int? educationPoints = education < 0 || withSpouse is null ? null : EducationPoints(education, withSpouse.Value);
        int? languagePoints = first is null || withSpouse is null ? null : first.Sum(skill => LanguagePoints(skill, withSpouse.Value));
        int? secondPoints = second;
        int? canadianPoints = canadianYears is null || withSpouse is null ? null : CanadianWorkPoints(canadianYears.Value, withSpouse.Value);

        var coreLines = new List<CrsLine>
        {
            Line("Age", agePoints),
            Line("Education", educationPoints),
            Line("First official language", languagePoints),
            Line("Second official language", secondPoints),
            Line("Canadian work experience", canadianPoints)
        };

        int? spouseEduPoints = withSpouse != true ? 0 : spouseEducation is null or < 0 ? null : SpouseEducationPoints(spouseEducation.Value);
        int? spouseLangPoints = withSpouse != true ? 0 : spouseLanguage is null ? null : Math.Min(20, SpouseLanguagePoints(spouseLanguage.Value) * 4);
        int? spouseWorkPoints = withSpouse != true ? 0 : spouseCanadian is null ? null : SpouseWorkPoints(spouseCanadian.Value);
        var spouseLines = new List<CrsLine>
        {
            Line(withSpouse == true ? "Spouse education" : "No spouse factors", spouseEduPoints),
            Line("Spouse language", withSpouse == true ? spouseLangPoints : 0),
            Line("Spouse Canadian work", withSpouse == true ? spouseWorkPoints : 0)
        };

        var transfer = Transfer(education, first, canadianYears, foreignYears, certificate == true, gaps.Count > 0 && (education < 0 || first is null || canadianYears is null || foreignYears is null || certificate is null));
        var transferLines = new List<CrsLine>
        {
            Line("Education and language", transfer.EducationLanguage),
            Line("Education and Canadian work", transfer.EducationWork),
            Line("Foreign work and language", transfer.ForeignLanguage),
            Line("Foreign work and Canadian work", transfer.ForeignWork),
            Line("Certificate of qualification", transfer.Certificate)
        };

        int? studyPoints = canadianStudy switch
        {
            "one_two" => 15,
            "three_plus" => 30,
            "none" => 0,
            _ => null
        };
        int? frenchBonus = FrenchBonus(first, SecondSkills(answers));
        int? siblingPoints = sibling is null ? null : sibling.Value ? 15 : 0;
        int? nominationPoints = nominated is null ? null : nominated.Value ? 600 : 0;
        var additionalLines = new List<CrsLine>
        {
            Line("Canadian study", studyPoints),
            Line("French additional points", frenchBonus),
            Line("Sibling in Canada", siblingPoints),
            Line("Provincial nomination", nominationPoints),
            new CrsLine("Arranged employment", 0, false)
        };

        if (SecondSkills(answers) is int?[] french && french.Any(skill => skill is null) && french.Any(skill => skill is not null))
            gaps.Add("French language is only partly entered.");
        var groups = new[]
        {
            Group("Core and human capital", coreLines),
            Group("Spouse", spouseLines),
            Group("Skill transferability", transferLines),
            Group("Additional", additionalLines)
        };
        int? total = groups.All(group => group.Points is not null) && gaps.Count == 0
            ? groups.Sum(group => group.Points!.Value)
            : null;
        return new CrsEstimate(Version, Effective, Source, Notice, JobOfferNote, total, groups, gaps.Distinct().ToArray());
    }

    private static CrsLine Line(string label, int? points) => new(label, points, points is null);

    private static CrsGroup Group(string name, IReadOnlyList<CrsLine> lines) =>
        new(name, lines.Any(line => line.Gap) ? null : lines.Sum(line => line.Points ?? 0), lines);

    private static int EducationFromHistory(IReadOnlyDictionary<string, string> answers, List<string> gaps)
    {
        if (answers.TryGetValue("education.level", out var level) && !string.IsNullOrWhiteSpace(level))
            return Education(answers, gaps);
        var credential = HistoryRules.HighestCredential(HistoryRules.Read(answers.TryGetValue(HistoryRules.Key, out var raw) ? raw : null).Entries);
        if (credential is null)
            return Education(answers, gaps);
        var rank = HistoryRules.CredentialRank(credential);
        if (rank < 0)
            gaps.Add("Education level is not a CRS level.");
        return rank;
    }

    private static (int? Canadian, int? Foreign) WorkYears(IReadOnlyDictionary<string, string> answers, DateOnly asOf, List<string> gaps)
    {
        var document = HistoryRules.Read(answers.TryGetValue(HistoryRules.Key, out var raw) ? raw : null);
        if (document.Entries.Count == 0)
            return (Years(answers, "employment.canadian_years", "Canadian work experience", gaps), Years(answers, "employment.foreign_years", "Foreign work experience", gaps));
        var skilled = HistoryRules.SkilledYears(document.Entries, asOf);
        foreach (var gap in skilled.Gaps)
            gaps.Add(gap);
        return (skilled.CanadianYears, skilled.ForeignYears);
    }

    private static bool? Married(IReadOnlyDictionary<string, string> answers, List<string> gaps)
    {
        if (!answers.TryGetValue("person.marital_status", out var status) || string.IsNullOrWhiteSpace(status))
        {
            gaps.Add("Marital status is missing.");
            return null;
        }

        return status is "married" or "common_law";
    }

    private static int? Age(IReadOnlyDictionary<string, string> answers, DateOnly asOf, List<string> gaps)
    {
        if (!answers.TryGetValue("person.date_of_birth", out var raw) || !DateOnly.TryParse(raw, out var born))
        {
            gaps.Add("Date of birth is missing.");
            return null;
        }

        var age = asOf.Year - born.Year;
        if (born > asOf.AddYears(-age))
            age--;
        return age;
    }

    private static int Education(IReadOnlyDictionary<string, string> answers, List<string> gaps, string key = "education.level", string label = "Education level")
    {
        if (!answers.TryGetValue(key, out var level) || string.IsNullOrWhiteSpace(level))
        {
            gaps.Add(label + " is missing.");
            return -1;
        }

        var rank = level switch
        {
            "less_than_secondary" => 0,
            "secondary" => 1,
            "one_year" => 2,
            "two_year" => 3,
            "bachelors" => 4,
            "two_or_more" => 5,
            "masters" => 6,
            "phd" => 7,
            _ => -1
        };
        if (rank < 0)
            gaps.Add(label + " is not a CRS level.");
        return rank;
    }

    private static int[]? FirstLanguage(IReadOnlyDictionary<string, string> answers, List<string> gaps)
    {
        var skills = new[]
        {
            Skill(answers, "language.english_reading", "English reading", gaps),
            Skill(answers, "language.english_writing", "English writing", gaps),
            Skill(answers, "language.english_listening", "English listening", gaps),
            Skill(answers, "language.english_speaking", "English speaking", gaps)
        };
        return skills.Any(skill => skill is null) ? null : skills.Select(skill => skill!.Value).ToArray();
    }

    private static int?[]? SecondSkills(IReadOnlyDictionary<string, string> answers)
    {
        var keys = new[] { "language.french_reading", "language.french_writing", "language.french_listening", "language.french_speaking" };
        if (keys.All(key => !answers.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value)))
            return null;
        return keys.Select(key => Skill(answers, key, key, new List<string>())).ToArray();
    }

    private static int? SecondLanguage(IReadOnlyDictionary<string, string> answers, bool withSpouse)
    {
        var skills = SecondSkills(answers);
        if (skills is null)
            return 0;
        if (skills.Any(skill => skill is null))
            return null;
        var raw = skills.Sum(skill => SecondLanguagePoints(skill!.Value));
        return Math.Min(withSpouse ? 22 : 24, raw);
    }

    private static int? FrenchBonus(int[]? english, int?[]? french)
    {
        if (french is null)
            return 0;
        if (french.Any(skill => skill is null) || english is null)
            return null;
        if (french.Any(skill => skill < 7))
            return 0;
        return english.All(skill => skill <= 4) ? 25 : english.All(skill => skill >= 5) ? 50 : 0;
    }

    private static int? Skill(IReadOnlyDictionary<string, string> answers, string key, string label, List<string> gaps)
    {
        if (!answers.TryGetValue(key, out var raw) || !int.TryParse(raw, out var level))
        {
            gaps.Add(label + " is missing.");
            return null;
        }

        return level;
    }

    private static int? Years(IReadOnlyDictionary<string, string> answers, string key, string label, List<string> gaps)
    {
        if (!answers.TryGetValue(key, out var raw) || !int.TryParse(raw, out var years))
        {
            gaps.Add(label + " is missing.");
            return null;
        }

        return Math.Max(0, years);
    }

    private static int? OptionalInt(IReadOnlyDictionary<string, string> answers, string key, string label, List<string> gaps) =>
        Skill(answers, key, label, gaps);

    private static string? Choice(IReadOnlyDictionary<string, string> answers, string key, string label, List<string> gaps)
    {
        if (!answers.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
        {
            gaps.Add(label + " is missing.");
            return null;
        }

        return value;
    }

    private static bool? YesNo(IReadOnlyDictionary<string, string> answers, string key, string label, List<string> gaps)
    {
        var value = Choice(answers, key, label, gaps);
        return value is null ? null : value is "yes" or "true";
    }

    private static int AgePoints(int age, bool spouse) => age switch
    {
        < 18 or >= 45 => 0,
        >= 20 and <= 29 => spouse ? 100 : 110,
        18 => spouse ? 90 : 99,
        19 => spouse ? 95 : 105,
        30 => spouse ? 95 : 105,
        31 => spouse ? 90 : 99,
        32 => spouse ? 85 : 94,
        33 => spouse ? 80 : 88,
        34 => spouse ? 75 : 83,
        35 => spouse ? 70 : 77,
        36 => spouse ? 65 : 72,
        37 => spouse ? 60 : 66,
        38 => spouse ? 55 : 61,
        39 => spouse ? 50 : 55,
        40 => spouse ? 45 : 50,
        41 => spouse ? 35 : 39,
        42 => spouse ? 25 : 28,
        43 => spouse ? 15 : 17,
        _ => spouse ? 5 : 6
    };

    private static int EducationPoints(int rank, bool spouse) => rank switch
    {
        0 => 0,
        1 => spouse ? 28 : 30,
        2 => spouse ? 84 : 90,
        3 => spouse ? 91 : 98,
        4 => spouse ? 112 : 120,
        5 => spouse ? 119 : 128,
        6 => spouse ? 126 : 135,
        _ => spouse ? 140 : 150
    };

    private static int LanguagePoints(int clb, bool spouse) => clb switch
    {
        <= 3 => 0,
        4 or 5 => 6,
        6 => spouse ? 8 : 9,
        7 => spouse ? 16 : 17,
        8 => spouse ? 22 : 23,
        9 => spouse ? 29 : 31,
        _ => spouse ? 32 : 34
    };

    private static int SecondLanguagePoints(int clb) => clb switch
    {
        <= 4 => 0,
        5 or 6 => 1,
        7 or 8 => 3,
        _ => 6
    };

    private static int CanadianWorkPoints(int years, bool spouse) => years switch
    {
        <= 0 => 0,
        1 => spouse ? 35 : 40,
        2 => spouse ? 46 : 53,
        3 => spouse ? 56 : 64,
        4 => spouse ? 63 : 72,
        _ => spouse ? 70 : 80
    };

    private static int SpouseEducationPoints(int rank) => rank switch
    {
        <= 0 => 0,
        1 => 2,
        2 => 6,
        3 => 7,
        4 => 8,
        5 => 9,
        _ => 10
    };

    private static int SpouseLanguagePoints(int clb) => clb switch
    {
        <= 4 => 0,
        5 or 6 => 1,
        7 or 8 => 3,
        _ => 5
    };

    private static int SpouseWorkPoints(int years) => years switch
    {
        <= 0 => 0,
        1 => 5,
        2 => 7,
        3 => 8,
        4 => 9,
        _ => 10
    };

    private readonly record struct TransferScore(int? EducationLanguage, int? EducationWork, int? ForeignLanguage, int? ForeignWork, int? Certificate);

    private static TransferScore Transfer(int education, int[]? first, int? canadianYears, int? foreignYears, bool certificate, bool incompleteInputs)
    {
        if (incompleteInputs || education < 0 || first is null || canadianYears is null || foreignYears is null)
            return new TransferScore(null, null, null, null, null);
        var min = first.Min();
        var strong = min >= 9;
        var good = min >= 7;
        var post = education >= 2;
        var higher = education >= 5;
        var eduLang = !post ? 0 : higher ? strong ? 50 : good ? 25 : 0 : strong ? 25 : good ? 13 : 0;
        var eduWork = !post || canadianYears <= 0 ? 0 : higher ? canadianYears >= 2 ? 50 : 25 : canadianYears >= 2 ? 25 : 13;
        var foreignLang = foreignYears <= 0 ? 0 : foreignYears >= 3 ? strong ? 50 : good ? 25 : 0 : strong ? 25 : good ? 13 : 0;
        var foreignWork = foreignYears <= 0 || canadianYears <= 0 ? 0 : foreignYears >= 3 ? canadianYears >= 2 ? 50 : 25 : canadianYears >= 2 ? 25 : 13;
        var cert = !certificate ? 0 : min >= 7 ? 50 : min >= 5 ? 25 : 0;
        if (eduLang + eduWork > 50)
            eduWork = 50 - eduLang;
        if (foreignLang + foreignWork > 50)
            foreignWork = 50 - foreignLang;
        var combined = eduLang + eduWork + foreignLang + foreignWork + cert;
        if (combined > 100)
            cert = Math.Max(0, cert - (combined - 100));
        return new TransferScore(eduLang, eduWork, foreignLang, foreignWork, cert);
    }
}
