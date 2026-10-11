using System.Globalization;

namespace Intake.Rules;

/// <summary>
/// Maps stored answers onto IMM 5707 (01-2023). The form has no AcroForm widgets,
/// so the values are written into the datasets packet. Parent 1 receives the
/// mother and parent 2 the father, which is the order on IMM 5645.
/// </summary>
public static class Imm5707
{
    public const string Code = "IMM5707";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers)
    {
        var datasets = new List<Imm5476Dataset>();

        void put(string tag, int which, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            datasets.Add(new Imm5476Dataset(tag, which, value.Trim(), false));
        }

        put("FamilyName", 0, Take(answers, "person.family_name"));
        put("GivenNames", 0, Take(answers, "person.given_names"));
        put("DOB", 0, Date(answers, "person.date_of_birth"));
        put("COB", 0, Take(answers, "person.country_of_birth"));
        put("MaritalStatus", 0, Marital(Take(answers, "person.marital_status")));
        put("FamilyName", 1, Take(answers, "spouse.family_name"));
        put("GivenNames", 1, Take(answers, "spouse.given_names"));
        put("DOB", 1, Date(answers, "spouse.date_of_birth"));
        put("FamilyName", 2, Take(answers, "family.mother_name"));
        put("FamilyName", 3, Take(answers, "family.father_name"));

        return new Imm5476Instruction(Array.Empty<Imm5476Text>(), Array.Empty<Imm5476Choice>(), datasets);
    }

    private static string? Marital(string? status) => status switch
    {
        "single" => "Single",
        "married" => "Married",
        "common_law" => "Common-law",
        "divorced" => "Divorced",
        "separated" => "Legally separated",
        "widowed" => "Widowed",
        _ => null
    };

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
