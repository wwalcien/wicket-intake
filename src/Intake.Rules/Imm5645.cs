using System.Globalization;
using System.Linq;

namespace Intake.Rules;

/// <summary>
/// Maps stored answers onto IMM 5645 (01-2021). Married is left blank because the
/// form splits that status into two choices this file does not record.
/// </summary>
public static class Imm5645
{
    public const string Code = "IMM5645";

    private const string Root = "IMM_5645[0].page1[0]";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers, IEnumerable<string> programs)
    {
        var text = new List<Imm5476Text>();
        var datasets = new List<Imm5476Dataset>();
        var checks = new List<Imm5476Choice>();
        var programList = programs as IReadOnlyCollection<string> ?? programs.ToArray();

        void put(string path, string tag, int which, string? value, string? label = null)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            var trimmed = value.Trim();
            text.Add(new Imm5476Text(path, trimmed, false, label));
            datasets.Add(new Imm5476Dataset(tag, which, trimmed, false));
        }

        void mark(string path, string tag)
        {
            checks.Add(new Imm5476Choice(path, "1"));
            datasets.Add(new Imm5476Dataset(tag, 0, "1", false, true));
        }

        put(Root + ".SectionA[0].Applicant[0].AppName[0]", "AppName", 0, Person(answers, "person.family_name", "person.given_names"));
        put(Root + ".SectionA[0].Applicant[0].AppDOB[0]", "AppDOB", 0, Date(answers, "person.date_of_birth"));
        put(Root + ".SectionA[0].Applicant[0].AppCOB[0]", "AppCOB", 0, Take(answers, "person.country_of_birth"));
        put(Root + ".SectionA[0].Applicant[0].AppAddress[0]", "AppAddress", 0, Place(answers));
        var marital = Marital(Take(answers, "person.marital_status"));
        if (marital is not null)
            put(Root + ".SectionA[0].Applicant[0].ChildMStatus[0]", "ChildMStatus", 0, marital.Value.Code, marital.Value.Label);

        put(Root + ".SectionA[0].Spouse[0].SpouseName[0]", "SpouseName", 0, Person(answers, "spouse.family_name", "spouse.given_names"));
        put(Root + ".SectionA[0].Spouse[0].SpouseDOB[0]", "SpouseDOB", 0, Date(answers, "spouse.date_of_birth"));
        put(Root + ".SectionA[0].Mother[0].MotherName[0]", "MotherName", 0, Take(answers, "family.mother_name"));
        put(Root + ".SectionA[0].Father[0].FatherName[0]", "FatherName", 0, Take(answers, "family.father_name"));

        if (programList.Contains("visitor"))
            mark(Root + ".Subform1[0].Visitor[0]", "Visitor");
        if (programList.Contains("study"))
            mark(Root + ".Subform1[0].Student[0]", "Student");
        if (programList.Contains("work"))
            mark(Root + ".Subform1[0].Worker[0]", "Worker");

        return new Imm5476Instruction(text, Array.Empty<Imm5476Choice>(), datasets, checks);
    }

    private static (string Code, string Label)? Marital(string? status) => status switch
    {
        "single" => ("7", "Single"),
        "common_law" => ("2", "Common-law"),
        "divorced" => ("3", "Divorced"),
        "separated" => ("4", "Legally separated"),
        "widowed" => ("8", "Widowed"),
        _ => null
    };

    private static string? Person(IReadOnlyDictionary<string, string> answers, string familyKey, string givenKey)
    {
        var family = Take(answers, familyKey);
        var given = Take(answers, givenKey);
        if (family is null)
            return given;
        if (given is null)
            return family;
        return family + ", " + given;
    }

    private static string? Place(IReadOnlyDictionary<string, string> answers)
    {
        var city = Take(answers, "address.city");
        var country = Take(answers, "address.country");
        if (city is null)
            return country;
        if (country is null)
            return city;
        return city + ", " + country;
    }

    private static string? Date(IReadOnlyDictionary<string, string> answers, string key)
    {
        var value = Take(answers, key);
        return value is not null && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? value
            : null;
    }

    private static string? Take(IReadOnlyDictionary<string, string> bag, string key)
    {
        return bag.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }
}
