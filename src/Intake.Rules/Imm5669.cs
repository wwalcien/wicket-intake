using System.Globalization;

namespace Intake.Rules;

/// <summary>
/// Maps answers onto Schedule A, IMM 5669 (05-2021). The blank stores values in
/// the template. The signature and the witness block stay blank.
/// </summary>
public static class Imm5669
{
    public const string Code = "IMM5669";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers)
    {
        var fields = new List<ImmField>();

        void put(string path, string? value, string kind = "text", int max = 300)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            var trimmed = value.Trim();
            if (trimmed.Length > max)
                trimmed = trimmed[..max];
            fields.Add(new ImmField(path, trimmed, kind));
        }

        void yn(string path, string? value)
        {
            var mark = value switch
            {
                "yes" => "1",
                "no" => "2",
                _ => null
            };
            put(path, mark, "integer", 1);
        }

        put("IMM_5669/page1/applicantChoice", "1", "integer", 1);
        put("IMM_5669/page1/familyName", Take(answers, "person.family_name"));
        put("IMM_5669/page1/givenName", Take(answers, "person.given_names"));
        put("IMM_5669/page1/OriginalLanguage2", Take(answers, "person.native_name"));
        put("IMM_5669/page1/birthDate3", Dated(Take(answers, "person.date_of_birth")), "date", 10);
        put("IMM_5669/page1/fathersFamilyName", Take(answers, "family.father_name"));
        put("IMM_5669/page1/fathersGivenName", Take(answers, "family.father_given"));
        put("IMM_5669/page1/fathersBirthDate", Dated(Take(answers, "family.father_dob")), "date", 10);
        put("IMM_5669/page1/FathersBirthCity", Take(answers, "family.father_city"));
        put("IMM_5669/page1/fathersBirthCountry", Take(answers, "family.father_country"));
        put("IMM_5669/page1/fathersDeathDate", Dated(Take(answers, "family.father_death")), "date", 10);
        put("IMM_5669/page1/mothersBirthFamilyName", Take(answers, "family.mother_name"));
        put("IMM_5669/page1/mothersGivenName", Take(answers, "family.mother_given"));
        put("IMM_5669/page1/mothersBirthDate", Dated(Take(answers, "family.mother_dob")), "date", 10);
        put("IMM_5669/page1/mothersBirthCity", Take(answers, "family.mother_city"));
        put("IMM_5669/page1/mothersBirthCountry", Take(answers, "family.mother_country"));
        put("IMM_5669/page1/mothersDeathDate", Dated(Take(answers, "family.mother_death")), "date", 10);

        yn("IMM_5669/page1/aYesNo", Take(answers, "declaration.convicted"));
        yn("IMM_5669/page1/bYesNo", Take(answers, "declaration.charged"));
        yn("IMM_5669/page1/cYesNo", Take(answers, "declaration.refugee_claim"));
        yn("IMM_5669/page1/dYesNo", Take(answers, "declaration.refused_pr"));
        yn("IMM_5669/page1/eYesNo", Take(answers, "declaration.removed"));
        yn("IMM_5669/page1/fYesNo", Take(answers, "declaration.war_crime"));
        yn("IMM_5669/page1/gYesNo", Take(answers, "declaration.violence"));
        yn("IMM_5669/page1/hYesNo", Take(answers, "declaration.violent_group"));
        yn("IMM_5669/page1/iYesNo", Take(answers, "declaration.criminal_group"));
        yn("IMM_5669/page1/jYesNo", Take(answers, "declaration.detained"));
        yn("IMM_5669/page1/kYesNo", Take(answers, "declaration.health"));
        put("IMM_5669/page1/ifYestoExplain", Take(answers, "declaration.details"), max: 800);

        put("IMM_5669/page2/elementary", Take(answers, "education.years_elementary"), max: 4);
        put("IMM_5669/page2/secondary", Take(answers, "education.years_secondary"), max: 4);
        put("IMM_5669/page2/university", Take(answers, "education.years_university"), max: 4);
        put("IMM_5669/page2/trade", Take(answers, "education.years_trade"), max: 4);

        const string school = "IMM_5669/page2/educationTable/Row1";
        put(school + "/fromDate", Month(Take(answers, "education.from")), max: 7);
        put(school + "/toDate", Month(Take(answers, "education.to")), max: 7);
        put(school + "/Cell3", Take(answers, "education.school"));
        put(school + "/Cell4", Place(Take(answers, "education.city"), Take(answers, "education.country")));
        put(school + "/Cell5", Take(answers, "education.credential"));
        put(school + "/Cell6", Take(answers, "education.field"));

        var activity = Take(answers, "employment.job") ?? Take(answers, "visit.occupation") ?? Take(answers, "employment.history");
        const string history = "IMM_5669/page2/personalHistoryTable/Row1";
        put(history + "/fromDate", Month(Take(answers, "employment.current_from")), max: 7);
        put(history + "/Cell3", activity);
        put(history + "/Cell4", Place(Take(answers, "employment.city"), Take(answers, "employment.country")));
        put(history + "/Cell5", Take(answers, "residence.status"));
        put(history + "/Cell6", Take(answers, "employment.employer"));

        put("IMM_5669/page2/membershipTable/Row1/Cell3", Take(answers, "declaration.organizations"));
        put("IMM_5669/page2/governmentPositionsTable/Row1/Cell3", Take(answers, "declaration.government"));
        put("IMM_5669/page3/militaryServiceTable1/Row1/Cell3", Take(answers, "declaration.military"));
        put("IMM_5669/page3/addressTable/Row1/Cell3", Take(answers, "declaration.addresses"));

        return new Imm5476Instruction(
            Array.Empty<Imm5476Text>(),
            Array.Empty<Imm5476Choice>(),
            Array.Empty<Imm5476Dataset>(),
            null,
            null,
            fields);
    }

    private static string? Take(IReadOnlyDictionary<string, string> answers, string key) =>
        answers.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static string? Dated(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !DateOnly.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        var text = raw.Trim();
        return text == date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? text : null;
    }

    private static string? Month(string? raw)
    {
        var dated = Dated(raw);
        return dated is null ? null : dated[..7];
    }

    private static string? Place(string? city, string? country)
    {
        if (city is null)
            return country;
        if (country is null)
            return city;
        return city + ", " + country;
    }
}
